using System.Diagnostics;
using System.Text;
using System.Text.Json;
using NOVA.Contracts.Automation;

namespace NOVA.PowerShell;

internal sealed class PowerShellWorkerStartException : Exception
{
    public PowerShellWorkerStartException(string errorCode, string safeMessage)
        : base(safeMessage)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}

internal sealed class PowerShellWorkerCrashedException : Exception
{
    public PowerShellWorkerCrashedException()
        : base("The PowerShell worker process stopped unexpectedly.")
    {
    }
}

internal sealed class ProtocolLineReader
{
    private readonly Stream _stream;
    private readonly byte[] _buffer = new byte[4096];
    private int _start;
    private int _end;

    public ProtocolLineReader(Stream stream)
    {
        _stream = stream;
    }

    public async Task<byte[]?> ReadLineAsync(CancellationToken cancellationToken)
    {
        using var line = new MemoryStream();
        while (true)
        {
            if (_start == _end)
            {
                _start = 0;
                _end = await _stream.ReadAsync(_buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (_end == 0)
                {
                    if (line.Length == 0)
                    {
                        return null;
                    }

                    throw new EndOfStreamException("The worker stream ended before a complete protocol line was received.");
                }
            }

            var newlineIndex = Array.IndexOf(_buffer, (byte)'\n', _start, _end - _start);
            var takeEnd = newlineIndex >= 0 ? newlineIndex : _end;
            var takeCount = takeEnd - _start;
            if (line.Length + takeCount > PowerShellHostContract.MaxProtocolLineBytes)
            {
                throw new PowerShellProtocolException("response_too_large", "The worker response exceeded the protocol line-size limit.");
            }

            line.Write(_buffer, _start, takeCount);
            if (newlineIndex >= 0)
            {
                _start = newlineIndex + 1;
                var bytes = line.ToArray();
                if (bytes.Length > 0 && bytes[^1] == (byte)'\r')
                {
                    return bytes[..^1];
                }

                return bytes;
            }

            _start = _end;
        }
    }
}

internal sealed class PowerShellWorkerConnection : IAsyncDisposable
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Process _process;
    private readonly Stream _inputStream;
    private readonly ProtocolLineReader _lineReader;
    private readonly Task _stderrDrainTask;
    private int _disposed;

    private PowerShellWorkerConnection(Process process, Stream inputStream, ProtocolLineReader lineReader, Task stderrDrainTask)
    {
        _process = process;
        _inputStream = inputStream;
        _lineReader = lineReader;
        _stderrDrainTask = stderrDrainTask;
    }

    public string ModuleId { get; private set; } = string.Empty;
    public string ModuleVersion { get; private set; } = string.Empty;
    public string PsVersion { get; private set; } = string.Empty;
    public long StderrBytesDrained { get; private set; }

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

    public static async Task<PowerShellWorkerConnection> StartAsync(
        string powerShellExecutablePath,
        string workerScriptPath,
        string scratchDirectoryPath,
        string moduleId,
        string moduleVersion,
        string manifestSha256,
        string scriptSha256,
        string functionsConfigurationJson,
        string? requiredPowerShellVersion,
        int startupTimeoutMilliseconds,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = powerShellExecutablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = scratchDirectoryPath
        };
        foreach (var argument in new[]
                 {
                     "-NoLogo",
                     "-NoProfile",
                     "-NonInteractive",
                     "-ExecutionPolicy",
                     "Bypass",
                     "-File",
                     workerScriptPath
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment.Clear();
        CopyIfPresent(startInfo.Environment, "SystemRoot");
        CopyIfPresent(startInfo.Environment, "SystemDrive");
        CopyIfPresent(startInfo.Environment, "WINDIR");
        startInfo.Environment["TEMP"] = scratchDirectoryPath;
        startInfo.Environment["TMP"] = scratchDirectoryPath;
        startInfo.Environment["PSModulePath"] = string.Empty;
        startInfo.Environment["POWERSHELL_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["POWERSHELL_UPDATECHECK"] = "Off";
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.Environment["NOVA_PS_HOST_CONFIG"] = functionsConfigurationJson;

        Process? process = null;
        try
        {
            process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new PowerShellWorkerStartException("worker_start_failed", "The PowerShell worker process did not start.");
            }

            var inputStream = process.StandardInput.BaseStream;
            var outputStream = process.StandardOutput.BaseStream;
            var errorStream = process.StandardError.BaseStream;
            var lineReader = new ProtocolLineReader(outputStream);
            var stderrDrainTask = DrainStderrAsync(errorStream);
            var connection = new PowerShellWorkerConnection(process, inputStream, lineReader, stderrDrainTask);

            using var startupCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            startupCts.CancelAfter(startupTimeoutMilliseconds);
            byte[]? readyBytes;
            try
            {
                readyBytes = await lineReader.ReadLineAsync(startupCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
            catch (OperationCanceledException)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw new PowerShellWorkerStartException("worker_start_timeout", "The PowerShell worker did not become ready within the deadline.");
            }
            catch (PowerShellProtocolException exception)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw new PowerShellWorkerStartException(exception.ErrorCode, "The PowerShell worker handshake was invalid.");
            }
            catch (Exception exception) when (exception is IOException or EndOfStreamException or ObjectDisposedException)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw new PowerShellWorkerStartException("worker_start_failed", "The PowerShell worker stopped before it became ready.");
            }

            if (readyBytes is null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw new PowerShellWorkerStartException("worker_start_failed", "The PowerShell worker produced no ready message.");
            }

            string readyLine;
            try
            {
                readyLine = StrictUtf8.GetString(readyBytes);
            }
            catch (DecoderFallbackException)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw new PowerShellWorkerStartException("worker_handshake_invalid", "The PowerShell worker ready message was not valid UTF-8.");
            }

            WorkerReadyInfo ready;
            try
            {
                ready = PowerShellProtocol.ParseReadyMessage(readyLine);
            }
            catch (PowerShellProtocolException exception)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw new PowerShellWorkerStartException(exception.ErrorCode, "The PowerShell worker handshake was rejected.");
            }

            var validationError = ValidateReady(
                ready,
                moduleId,
                moduleVersion,
                manifestSha256,
                scriptSha256,
                requiredPowerShellVersion);
            if (validationError is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw new PowerShellWorkerStartException(validationError, "The PowerShell worker handshake did not match the approved host configuration.");
            }

            connection.ModuleId = ready.ModuleId;
            connection.ModuleVersion = ready.ModuleVersion;
            connection.PsVersion = ready.PsVersion;
            return connection;
        }
        catch (PowerShellWorkerStartException)
        {
            process?.Dispose();
            throw;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            SafeKillProcess(process);
            process?.Dispose();
            throw new PowerShellWorkerStartException("worker_start_failed", "The PowerShell worker could not be started.");
        }
    }

    public async Task<string> SendAsync(
        string requestLine,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        CancellationToken shutdownToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (HasExited)
        {
            throw new PowerShellWorkerCrashedException();
        }

        var requestBytes = StrictUtf8.GetBytes(requestLine + "\n");
        if (requestBytes.Length > PowerShellHostContract.MaxProtocolLineBytes + 1)
        {
            throw new PowerShellProtocolException("request_too_large", "The request exceeded the protocol line-size limit.");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, shutdownToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await _inputStream.WriteAsync(requestBytes.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
            await _inputStream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
            var responseBytes = await _lineReader.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false);
            if (responseBytes is null)
            {
                throw new PowerShellWorkerCrashedException();
            }

            try
            {
                return StrictUtf8.GetString(responseBytes);
            }
            catch (DecoderFallbackException)
            {
                throw new PowerShellProtocolException("protocol_invalid", "The worker response was not valid UTF-8.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
        {
            await DisposeAsync().ConfigureAwait(false);
            throw new OperationCanceledException("The PowerShell host is stopping.", shutdownToken);
        }
        catch (OperationCanceledException)
        {
            await DisposeAsync().ConfigureAwait(false);
            throw new TimeoutException("The PowerShell worker exceeded the invocation deadline.");
        }
        catch (PowerShellProtocolException)
        {
            await DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception exception) when (exception is IOException or EndOfStreamException or ObjectDisposedException or InvalidOperationException)
        {
            await DisposeAsync().ConfigureAwait(false);
            throw new PowerShellWorkerCrashedException();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            if (!HasExited)
            {
                try
                {
                    _process.StandardInput.Close();
                }
                catch (Exception exception) when (exception is InvalidOperationException or IOException or ObjectDisposedException)
                {
                    // Standard input may already be closed after a failure.
                }

                if (!_process.WaitForExit(1000))
                {
                    SafeKillProcess(_process);
                }
            }
        }
        finally
        {
            try
            {
                await _stderrDrainTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or IOException or ObjectDisposedException or OperationCanceledException)
            {
                // Diagnostics drain is best-effort during shutdown.
            }

            _process.Dispose();
        }
    }

    private static string? ValidateReady(
        WorkerReadyInfo ready,
        string expectedModuleId,
        string expectedModuleVersion,
        string expectedManifestSha256,
        string expectedScriptSha256,
        string? requiredPowerShellVersion)
    {
        if (!string.Equals(ready.ModuleId, expectedModuleId, StringComparison.Ordinal))
        {
            return "module_mismatch";
        }

        if (!string.Equals(ready.ModuleVersion, expectedModuleVersion, StringComparison.Ordinal))
        {
            return "module_version_mismatch";
        }

        if (!string.Equals(ready.ScriptSha256, expectedScriptSha256, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(ready.ManifestSha256, expectedManifestSha256, StringComparison.OrdinalIgnoreCase))
        {
            return "module_hash_mismatch";
        }

        if (!string.Equals(ready.PsEdition, "Core", StringComparison.Ordinal))
        {
            return "powershell_runtime_invalid";
        }

        if (!Version.TryParse(ready.PsVersion, out var version) || version.Major != 7)
        {
            return "powershell_runtime_invalid";
        }

        if (!string.IsNullOrWhiteSpace(requiredPowerShellVersion) &&
            !string.Equals(ready.PsVersion, requiredPowerShellVersion, StringComparison.Ordinal))
        {
            return "powershell_version_mismatch";
        }

        return null;
    }

    private static void CopyIfPresent(IDictionary<string, string?> environment, string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (!string.IsNullOrEmpty(value))
        {
            environment[name] = value;
        }
    }

    private static async Task DrainStderrAsync(Stream stream)
    {
        var buffer = new byte[4096];
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Stderr is drained and discarded; raw diagnostics are never logged.
        }
    }

    private static void SafeKillProcess(Process? process)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Process already exited or could not be killed; dispose still releases handles.
        }
    }
}
