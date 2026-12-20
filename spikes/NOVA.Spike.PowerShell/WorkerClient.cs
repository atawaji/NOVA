using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace NOVA.Spike.PowerShell;

internal sealed class WorkerInitializationException : Exception
{
    public WorkerInitializationException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}

internal sealed class WorkerClient : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Task<string> _stderrTask;
    private bool _disposed;

    private WorkerClient(Process process)
    {
        _process = process;
        _stderrTask = process.StandardError.ReadToEndAsync();
    }

    public int Pid => _process.Id;
    public string PsVersion { get; private set; } = string.Empty;
    public string PsEdition { get; private set; } = string.Empty;
    public string ModuleVersion { get; private set; } = string.Empty;
    public string ModuleSha256 { get; private set; } = string.Empty;

    public bool HasExited
    {
        get
        {
            try
            {
                return _process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }

    public double WorkingSetMb => Math.Round(_process.WorkingSet64 / 1048576.0, 2);
    public double PrivateMemoryMb => Math.Round(_process.PrivateMemorySize64 / 1048576.0, 2);

    public static async Task<WorkerClient> StartAsync(
        string pwshPath,
        string workerPath,
        string moduleDir,
        string expectedModuleHash,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = pwshPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            WorkingDirectory = Path.GetDirectoryName(moduleDir) ?? AppContext.BaseDirectory,
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", workerPath })
        {
            psi.ArgumentList.Add(argument);
        }
        psi.Environment["NOVA_SPIKE_MODULE_PATH"] = moduleDir;
        psi.Environment["NOVA_SPIKE_MODULE_SHA256"] = expectedModuleHash;
        psi.Environment["PSModulePath"] = string.Empty;
        psi.Environment["POWERSHELL_TELEMETRY_OPTOUT"] = "1";
        psi.Environment["POWERSHELL_UPDATECHECK"] = "Off";

        var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
            {
                throw new WorkerInitializationException("worker_start_failed", "The PowerShell worker process did not start.");
            }
            var client = new WorkerClient(process);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            string? readyLine;
            try
            {
                readyLine = await process.StandardOutput.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                client.Kill();
                throw new WorkerInitializationException("worker_ready_timeout", "The PowerShell worker did not become ready within the deadline.");
            }
            if (string.IsNullOrWhiteSpace(readyLine))
            {
                client.Kill();
                throw new WorkerInitializationException("worker_ready_missing", "The PowerShell worker produced no ready message.");
            }
            if (Encoding.UTF8.GetByteCount(readyLine) > 65536)
            {
                client.Kill();
                throw new WorkerInitializationException("worker_ready_too_large", "The PowerShell worker ready message exceeded the size limit.");
            }
            using var document = JsonDocument.Parse(readyLine);
            var root = document.RootElement;
            var status = GetString(root, "status");
            if (!string.Equals(status, "Ready", StringComparison.Ordinal))
            {
                var errorCode = GetString(root, "errorCode") ?? "worker_not_ready";
                client.Kill();
                throw new WorkerInitializationException(errorCode, "The PowerShell worker rejected initialization.");
            }
            if (!root.TryGetProperty("protocolVersion", out var protocol) || protocol.GetInt32() != 1)
            {
                client.Kill();
                throw new WorkerInitializationException("protocol_version_mismatch", "The PowerShell worker protocol version is unsupported.");
            }
            if (!string.Equals(GetString(root, "moduleId"), "nova.spike.echo", StringComparison.Ordinal))
            {
                client.Kill();
                throw new WorkerInitializationException("module_not_allowed", "The PowerShell worker loaded an unexpected module.");
            }
            client.PsVersion = GetString(root, "psVersion") ?? string.Empty;
            client.PsEdition = GetString(root, "psEdition") ?? string.Empty;
            client.ModuleVersion = GetString(root, "moduleVersion") ?? string.Empty;
            client.ModuleSha256 = GetString(root, "moduleSha256") ?? string.Empty;
            if (!string.Equals(client.ModuleSha256, expectedModuleHash, StringComparison.OrdinalIgnoreCase))
            {
                client.Kill();
                throw new WorkerInitializationException("module_hash_mismatch", "The worker module hash does not match the host expectation.");
            }
            if (!string.Equals(client.ModuleVersion, "1.0.0", StringComparison.Ordinal))
            {
                client.Kill();
                throw new WorkerInitializationException("module_version_mismatch", "The worker module version does not match the host expectation.");
            }
            return client;
        }
        catch (WorkerInitializationException)
        {
            process.Dispose();
            throw;
        }
        catch (Exception ex)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // Process already exited.
            }
            process.Dispose();
            throw new WorkerInitializationException("worker_start_failed", $"The PowerShell worker could not be started: {ex.Message}");
        }
    }

    public async Task<HostResult> SendAsync(HostRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var line = JsonSerializer.Serialize(request, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });
        var responseLine = await SendRawLineAsync(line, timeout, cancellationToken).ConfigureAwait(false);
        return ProtocolValidator.ParseResponse(responseLine);
    }

    public async Task<string> SendRawLineAsync(string line, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (line.Contains('\n', StringComparison.Ordinal) || line.Contains('\r', StringComparison.Ordinal))
        {
            throw new ArgumentException("Protocol lines must not contain CR or LF.", nameof(line));
        }
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await _process.StandardInput.WriteLineAsync(line.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
            var responseLine = await _process.StandardOutput.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("Worker closed standard output before responding.");
            if (Encoding.UTF8.GetByteCount(responseLine) > 65536)
            {
                Kill();
                throw new InvalidOperationException("Worker response exceeded the protocol line-size limit.");
            }
            return responseLine;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Kill();
            throw;
        }
        catch (OperationCanceledException)
        {
            Kill();
            throw new TimeoutException("The PowerShell worker exceeded the request deadline.");
        }
        catch (IOException)
        {
            Kill();
            throw;
        }
    }

    public void Kill()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
            // Process already exited or was never started.
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        try
        {
            if (!HasExited)
            {
                try
                {
                    _process.StandardInput.Close();
                }
                catch (InvalidOperationException)
                {
                    // Standard input is already closed.
                }
                if (!_process.WaitForExit(2000))
                {
                    Kill();
                }
            }
        }
        finally
        {
            try
            {
                await _stderrTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Diagnostics drain is best-effort during shutdown.
            }
            catch (IOException)
            {
                // Stderr pipe may already be closed after a kill.
            }
            _process.Dispose();
        }
    }
}
