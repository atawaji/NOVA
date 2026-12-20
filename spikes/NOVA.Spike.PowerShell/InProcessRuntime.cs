using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using SMA = System.Management.Automation;
using Pwsh = System.Management.Automation.PowerShell;

namespace NOVA.Spike.PowerShell;

internal sealed class InProcessRuntime : IAsyncDisposable
{
    private readonly RunspaceHolder _holder = new();

    public InProcessRuntime(string moduleDir)
    {
        try
        {
            _holder.OpenAndImport(moduleDir);
        }
        catch
        {
            _holder.Dispose();
            throw;
        }
    }

    public bool IsOpen => _holder.IsOpen;

    public async Task<HostResult> InvokeAsync(HostRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var startedUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var sw = Stopwatch.StartNew();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        using var ps = Pwsh.Create();
        ps.Runspace = _holder.Runspace;
        ps.AddCommand(request.FunctionId);
        foreach (var parameter in request.Parameters)
        {
            ps.AddParameter(parameter.Key, parameter.Value);
        }

        using var registration = linked.Token.Register(() =>
        {
            try
            {
                ps.Stop();
            }
            catch (InvalidOperationException)
            {
                // The pipeline may already have completed, been disposed, or stopped.
            }
        });

        try
        {
            var output = await Task.Run(() => ps.Invoke(), CancellationToken.None).ConfigureAwait(false);
            sw.Stop();
            if (linked.IsCancellationRequested)
            {
                return Cancelled(request, sw, cancellationToken);
            }
            if (ps.HadErrors)
            {
                return Failed(request, startedUtc, sw, "function_failed", "The approved PowerShell function failed. Diagnostics were redacted.");
            }
            if (output.Count != 1 || output[0].BaseObject is not SMA.PSCustomObject)
            {
                return Failed(request, startedUtc, sw, "invalid_output", "The function did not return exactly one structured object.");
            }
            return new HostResult
            {
                SchemaVersion = 1,
                CorrelationId = request.CorrelationId,
                Status = "Succeeded",
                Data = ToJsonElement(output[0]),
                Warnings = Array.Empty<string>(),
                StartedUtc = startedUtc,
                DurationMs = Round(sw.Elapsed.TotalMilliseconds),
                ModuleId = "nova.spike.echo",
                ModuleVersion = "1.0.0",
                FunctionId = request.FunctionId,
            };
        }
        catch (Exception ex) when (ex is SMA.PipelineStoppedException or SMA.RuntimeException or InvalidOperationException or ObjectDisposedException)
        {
            sw.Stop();
            if (linked.IsCancellationRequested)
            {
                return Cancelled(request, sw, cancellationToken);
            }
            return Failed(request, startedUtc, sw, "function_failed", "The PowerShell function failed. Diagnostics were redacted.");
        }
    }

    private static HostResult Cancelled(HostRequest request, Stopwatch sw, CancellationToken cancellationToken) =>
        HostResult.Cancelled(request.CorrelationId, request.FunctionId, cancellationToken.IsCancellationRequested ? "cancelled" : "timeout", "The invocation was cancelled or timed out.");

    private static HostResult Failed(HostRequest request, string startedUtc, Stopwatch sw, string errorCode, string safeMessage) =>
        new()
        {
            SchemaVersion = 1,
            CorrelationId = request.CorrelationId,
            Status = "Failed",
            ErrorCode = errorCode,
            SafeMessage = safeMessage,
            StartedUtc = startedUtc,
            DurationMs = Round(sw.Elapsed.TotalMilliseconds),
            ModuleId = "nova.spike.echo",
            ModuleVersion = "1.0.0",
            FunctionId = request.FunctionId,
        };

    private static JsonElement ToJsonElement(SMA.PSObject value)
    {
        var dictionary = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in value.Properties)
        {
            if (property.IsGettable)
            {
                dictionary[property.Name] = property.Value;
            }
        }
        return JsonSerializer.SerializeToElement(dictionary);
    }

    private static double Round(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);

    public ValueTask DisposeAsync()
    {
        _holder.Dispose();
        return ValueTask.CompletedTask;
    }
}

internal sealed class RunspaceHolder : IDisposable
{
    private SMA.Runspaces.Runspace? _runspace;

    public SMA.Runspaces.Runspace Runspace => _runspace ?? throw new InvalidOperationException("Runspace is not open.");

    public bool IsOpen => _runspace?.RunspaceStateInfo.State == SMA.Runspaces.RunspaceState.Opened;

    public void OpenAndImport(string moduleDir)
    {
        var initial = SMA.Runspaces.InitialSessionState.CreateDefault2();
        initial.ThreadOptions = SMA.Runspaces.PSThreadOptions.ReuseThread;
        initial.ExecutionPolicy = Microsoft.PowerShell.ExecutionPolicy.Bypass;
        _runspace = SMA.Runspaces.RunspaceFactory.CreateRunspace(initial);
        _runspace.Open();
        using var import = Pwsh.Create();
        import.Runspace = _runspace;
        import.AddCommand("Import-Module")
            .AddParameter("Name", Path.Combine(moduleDir, "NovaSpikeModule.psd1"))
            .AddParameter("Force", true);
        import.Invoke();
        if (import.HadErrors)
        {
            throw new InvalidOperationException("In-process runspace could not import the approved module.");
        }
    }

    public void Dispose()
    {
        if (_runspace is null)
        {
            return;
        }
        try
        {
            if (_runspace.RunspaceStateInfo.State == SMA.Runspaces.RunspaceState.Opened)
            {
                _runspace.Close();
            }
        }
        catch (InvalidOperationException)
        {
            // Runspace already closed by a stopped pipeline.
        }
        _runspace.Dispose();
        _runspace = null;
    }
}
