using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Automation;

namespace NOVA.PowerShell;

/// <summary>
/// Production out-of-process PowerShell automation host. It accepts only registered
/// approved module functions with validated typed parameters, manages a bounded worker
/// pool and queue, enforces timeouts and cancellation, validates structured output,
/// applies circuit-breaker protection and records privacy-safe audit events.
/// </summary>
public sealed class PowerShellHost : IPowerShellHost, IAsyncDisposable
{
    private readonly object _sync = new();
    private readonly string _powerShellExecutablePath;
    private readonly string _workerScriptPath;
    private readonly string _workerScriptSha256;
    private readonly string _scratchDirectoryPath;
    private readonly bool _ownsScratchDirectory;
    private readonly string? _requiredPowerShellVersion;
    private readonly int _maxWorkers;
    private readonly int _queueCapacity;
    private readonly int _defaultTimeoutMilliseconds;
    private readonly int _startupTimeoutMilliseconds;
    private readonly int _circuitFailureThreshold;
    private readonly TimeSpan _circuitCooldown;
    private readonly IReadOnlyDictionary<string, RegisteredPowerShellModule> _modules;
    private readonly Dictionary<string, string> _moduleConfigurations;
    private readonly IPowerShellHostAuditSink? _auditSink;
    private readonly SemaphoreSlim _workerSlots;
    private readonly CancellationTokenSource _shutdownCts = new();

    private readonly Dictionary<string, Stack<PowerShellWorkerConnection>> _idleWorkers = new(StringComparer.Ordinal);
    private readonly HashSet<PowerShellWorkerConnection> _activeWorkers = [];
    private PowerShellHostCircuitState _circuitState = PowerShellHostCircuitState.Closed;
    private DateTimeOffset _circuitOpenUntil;
    private bool _probeInFlight;
    private int _consecutiveInfrastructureFailures;
    private int _waiting;
    private int _busyWorkers;
    private int _peakConcurrentInvocations;
    private long _totalInvocations;
    private long _succeededInvocations;
    private long _failedInvocations;
    private long _rejectedInvocations;
    private long _totalWorkerStarts;
    private long _workerRecycleCount;
    private int _activeOperations;
    private TaskCompletionSource<bool>? _disposeWait;
    private int _disposed;

    /// <summary>Creates a configured PowerShell host.</summary>
    /// <param name="options">Bounded host options such as worker count, queue and timeouts.</param>
    /// <param name="approvedModules">Reviewed and integrity-pinned modules available for invocation.</param>
    /// <param name="auditSink">Optional privacy-safe activity/audit sink.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="PowerShellHostConfigurationException">Options, paths, assets or approved modules are invalid.</exception>
    public PowerShellHost(
        PowerShellHostOptions options,
        IEnumerable<ApprovedPowerShellModule>? approvedModules = null,
        IPowerShellHostAuditSink? auditSink = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _auditSink = auditSink;

        _maxWorkers = ValidateRange(options.MaxWorkers, 1, PowerShellHostContract.MaxWorkers, "Maximum worker count");
        _queueCapacity = ValidateRange(options.QueueCapacity, 1, PowerShellHostContract.MaxQueueCapacity, "Queue capacity");
        _defaultTimeoutMilliseconds = ValidateRange(
            options.DefaultTimeoutMilliseconds,
            PowerShellHostContract.MinTimeoutMilliseconds,
            PowerShellHostContract.MaxTimeoutMilliseconds,
            "Default timeout");
        _startupTimeoutMilliseconds = ValidateRange(
            options.WorkerStartupTimeoutMilliseconds,
            PowerShellHostContract.MinWorkerStartupTimeoutMilliseconds,
            PowerShellHostContract.MaxWorkerStartupTimeoutMilliseconds,
            "Worker startup timeout");
        _circuitFailureThreshold = ValidateRange(
            options.CircuitFailureThreshold,
            PowerShellHostContract.MinCircuitFailureThreshold,
            PowerShellHostContract.MaxCircuitFailureThreshold,
            "Circuit failure threshold");
        var cooldownSeconds = ValidateRange(
            options.CircuitCooldownSeconds,
            PowerShellHostContract.MinCircuitCooldownSeconds,
            PowerShellHostContract.MaxCircuitCooldownSeconds,
            "Circuit cooldown");
        _circuitCooldown = TimeSpan.FromSeconds(cooldownSeconds);
        _requiredPowerShellVersion = ValidateOptionalVersion(options.RequiredPowerShellVersion);

        _powerShellExecutablePath = ResolvePowerShellExecutable(options.PowerShellExecutablePath);
        (_workerScriptPath, _workerScriptSha256) = ResolveWorkerScript(options.WorkerScriptPath, options.WorkerScriptSha256);
        (_scratchDirectoryPath, _ownsScratchDirectory) = ResolveScratchDirectory(options.ScratchDirectoryPath);

        _modules = PowerShellModuleCatalog.Build(approvedModules);
        _moduleConfigurations = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var module in _modules.Values)
        {
            _moduleConfigurations.Add(module.Descriptor.ModuleId, SerializeModuleConfiguration(module));
        }

        _workerSlots = new SemaphoreSlim(_maxWorkers, _maxWorkers);
    }

    /// <inheritdoc />
    public async Task<PowerShellInvocationResult> InvokeAsync(
        PowerShellInvocationRequest request,
        CancellationToken cancellationToken = default)
    {
        var startedUtc = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        lock (_sync)
        {
            _totalInvocations++;
            _activeOperations++;
        }

        PowerShellInvocationResult result;
        try
        {
            result = await InvokeCoreAsync(request, cancellationToken, startedUtc).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result = CreateResult(
                request?.CorrelationId ?? Guid.NewGuid().ToString("N"),
                PowerShellInvocationStatus.Cancelled,
                null,
                Array.Empty<string>(),
                "invocation_cancelled",
                PowerShellProtocol.GetHostSafeMessage("invocation_cancelled"),
                startedUtc,
                request?.ModuleId ?? string.Empty,
                string.Empty,
                request?.FunctionId ?? string.Empty,
                outcomeUncertain: true,
                isRetrySafe: false);
        }
        catch (Exception)
        {
            result = CreateResult(
                request?.CorrelationId ?? Guid.NewGuid().ToString("N"),
                PowerShellInvocationStatus.Failed,
                null,
                Array.Empty<string>(),
                "host_error",
                PowerShellProtocol.GetHostSafeMessage("host_error"),
                startedUtc,
                request?.ModuleId ?? string.Empty,
                string.Empty,
                request?.FunctionId ?? string.Empty,
                outcomeUncertain: true,
                isRetrySafe: false);
        }

        stopwatch.Stop();
        result = result with { DurationMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3) };

        RecordOutcomeCounters(result.Status);
        CompleteOperation();
        await RecordAuditAsync(result).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public PowerShellHostHealth GetHealth()
    {
        lock (_sync)
        {
            RefreshCircuitStateLocked();
            var runningWorkers = _activeWorkers.Count;
            foreach (var stack in _idleWorkers.Values)
            {
                foreach (var connection in stack)
                {
                    if (!connection.HasExited)
                    {
                        runningWorkers++;
                    }
                }
            }

            return new PowerShellHostHealth(
                _circuitState,
                _maxWorkers,
                runningWorkers,
                _busyWorkers,
                _waiting,
                _peakConcurrentInvocations,
                _totalInvocations,
                _succeededInvocations,
                _failedInvocations,
                _rejectedInvocations,
                _totalWorkerStarts,
                _workerRecycleCount,
                _consecutiveInfrastructureFailures,
                _circuitState == PowerShellHostCircuitState.Open ? _circuitOpenUntil : null);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        List<PowerShellWorkerConnection> connections = [];
        lock (_sync)
        {
            if (_disposed != 0)
            {
                return;
            }

            _disposed = 1;
            foreach (var stack in _idleWorkers.Values)
            {
                connections.AddRange(stack);
            }

            _idleWorkers.Clear();
            connections.AddRange(_activeWorkers);
            _activeWorkers.Clear();
            _busyWorkers = 0;
        }

        _shutdownCts.Cancel();
        foreach (var connection in connections)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }

        Task waitTask;
        lock (_sync)
        {
            if (_activeOperations == 0)
            {
                waitTask = Task.CompletedTask;
            }
            else
            {
                _disposeWait ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                waitTask = _disposeWait.Task;
            }
        }

        var allStopped = true;
        try
        {
            await waitTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            allStopped = false;
        }

        if (allStopped)
        {
            _workerSlots.Dispose();
        }

        CleanupScratchDirectory();
    }

    private async Task<PowerShellInvocationResult> InvokeCoreAsync(
        PowerShellInvocationRequest request,
        CancellationToken cancellationToken,
        DateTimeOffset startedUtc)
    {
        var validation = PowerShellRequestValidator.Validate(request, _modules, _defaultTimeoutMilliseconds);
        if (!validation.IsValid || validation.Request is null)
        {
            return CreateResult(
                validation.CorrelationId,
                PowerShellInvocationStatus.Rejected,
                null,
                Array.Empty<string>(),
                validation.ErrorCode ?? "request_invalid",
                validation.SafeMessage ?? PowerShellProtocol.GetHostSafeMessage("request_invalid"),
                startedUtc,
                validation.ModuleId,
                validation.ModuleVersion,
                validation.FunctionId,
                outcomeUncertain: false,
                isRetrySafe: true);
        }

        var valid = validation.Request;
        if (Volatile.Read(ref _disposed) != 0)
        {
            return CreateHostRejection(valid, PowerShellInvocationStatus.Rejected, "host_disposed", startedUtc, isRetrySafe: true);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return CreateHostRejection(valid, PowerShellInvocationStatus.Cancelled, "invocation_cancelled", startedUtc, isRetrySafe: true);
        }

        var admission = TryEnterCircuit(out var circuitErrorCode);
        if (admission is CircuitAdmission.Open or CircuitAdmission.HalfOpenBusy)
        {
            var code = circuitErrorCode ?? "circuit_open";
            return CreateHostRejection(valid, PowerShellInvocationStatus.Rejected, code, startedUtc, isRetrySafe: true);
        }

        var isProbe = admission == CircuitAdmission.Probe;
        bool? infrastructureFailure = null;
        var workerSlotsAcquired = false;
        PowerShellWorkerConnection? connection = null;
        var keepWorker = false;
        var workerRecycled = false;
        var module = valid.Module;
        var moduleId = module.Descriptor.ModuleId;
        var moduleVersion = module.Descriptor.ModuleVersion;
        var functionId = valid.Function.FunctionId;

        try
        {
            if (!PowerShellModuleCatalog.VerifyIntegrity(module, out var integrityErrorCode))
            {
                foreach (var stale in EvictModuleWorkers(moduleId))
                {
                    await stale.DisposeAsync().ConfigureAwait(false);
                }

                return CreateHostRejection(valid, PowerShellInvocationStatus.Rejected, integrityErrorCode, startedUtc, isRetrySafe: true);
            }

            if (!await WaitForWorkerSlotAsync(cancellationToken).ConfigureAwait(false))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return CreateHostRejection(valid, PowerShellInvocationStatus.Cancelled, "invocation_cancelled", startedUtc, isRetrySafe: true);
                }

                if (Volatile.Read(ref _disposed) != 0 || _shutdownCts.IsCancellationRequested)
                {
                    return CreateHostRejection(valid, PowerShellInvocationStatus.Failed, "host_stopped", startedUtc, isRetrySafe: true);
                }

                return CreateHostRejection(valid, PowerShellInvocationStatus.Rejected, "queue_full", startedUtc, isRetrySafe: true);
            }

            workerSlotsAcquired = true;

            if (cancellationToken.IsCancellationRequested)
            {
                return CreateHostRejection(valid, PowerShellInvocationStatus.Cancelled, "invocation_cancelled", startedUtc, isRetrySafe: true);
            }

            if (Volatile.Read(ref _disposed) != 0 || _shutdownCts.IsCancellationRequested)
            {
                return CreateHostRejection(valid, PowerShellInvocationStatus.Failed, "host_stopped", startedUtc, isRetrySafe: true);
            }

            connection = await TryBorrowIdleWorkerAsync(moduleId).ConfigureAwait(false);
            if (connection is not null && !RegisterActiveWorker(connection))
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                connection = null;
                return CreateHostRejection(valid, PowerShellInvocationStatus.Failed, "host_stopped", startedUtc, isRetrySafe: true);
            }

            if (connection is null)
            {
                await EvictIdleWorkersForCapacityAsync().ConfigureAwait(false);
                if (!VerifyWorkerScriptIntegrity())
                {
                    infrastructureFailure = true;
                    return CreateHostRejection(
                        valid,
                        PowerShellInvocationStatus.Failed,
                        "worker_integrity_mismatch",
                        startedUtc,
                        isRetrySafe: true);
                }

                lock (_sync)
                {
                    _totalWorkerStarts++;
                }

                using var startupCts = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    _shutdownCts.Token);
                PowerShellWorkerConnection startedConnection;
                try
                {
                    startedConnection = await PowerShellWorkerConnection.StartAsync(
                        _powerShellExecutablePath,
                        _workerScriptPath,
                        _scratchDirectoryPath,
                        moduleId,
                        moduleVersion,
                        module.ManifestSha256,
                        module.ScriptSha256,
                        _moduleConfigurations[moduleId],
                        _requiredPowerShellVersion,
                        _startupTimeoutMilliseconds,
                        startupCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return CreateHostRejection(valid, PowerShellInvocationStatus.Cancelled, "invocation_cancelled", startedUtc, isRetrySafe: true);
                }
                catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested)
                {
                    return CreateHostRejection(valid, PowerShellInvocationStatus.Failed, "host_stopped", startedUtc, isRetrySafe: true);
                }
                catch (PowerShellWorkerStartException exception)
                {
                    infrastructureFailure = true;
                    return CreateHostRejection(
                        valid,
                        PowerShellInvocationStatus.Failed,
                        NormalizeErrorCode(exception.ErrorCode, "worker_start_failed"),
                        startedUtc,
                        isRetrySafe: true);
                }

                if (!RegisterActiveWorker(startedConnection))
                {
                    await startedConnection.DisposeAsync().ConfigureAwait(false);
                    return CreateHostRejection(valid, PowerShellInvocationStatus.Failed, "host_stopped", startedUtc, isRetrySafe: true);
                }

                connection = startedConnection;
            }

            string requestLine;
            try
            {
                requestLine = PowerShellProtocol.SerializeRequest(valid, valid.TimeoutMilliseconds);
            }
            catch (PowerShellProtocolException exception)
            {
                keepWorker = true;
                return CreateHostRejection(
                    valid,
                    PowerShellInvocationStatus.Rejected,
                    NormalizeErrorCode(exception.ErrorCode, "request_invalid"),
                    startedUtc,
                    isRetrySafe: true);
            }

            string? responseLine;
            try
            {
                responseLine = await connection.SendAsync(
                    requestLine,
                    TimeSpan.FromMilliseconds(valid.TimeoutMilliseconds),
                    cancellationToken,
                    _shutdownCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                keepWorker = false;
                MarkRecycled();
                infrastructureFailure = false;
                return CreateHostRejection(valid, PowerShellInvocationStatus.Cancelled, "invocation_cancelled", startedUtc, isRetrySafe: false, outcomeUncertain: true);
            }
            catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested)
            {
                keepWorker = false;
                MarkRecycled();
                infrastructureFailure = false;
                return CreateHostRejection(valid, PowerShellInvocationStatus.Failed, "host_stopped", startedUtc, isRetrySafe: false, outcomeUncertain: true);
            }
            catch (TimeoutException)
            {
                keepWorker = false;
                MarkRecycled();
                infrastructureFailure = true;
                return CreateHostRejection(valid, PowerShellInvocationStatus.TimedOut, "invocation_timeout", startedUtc, isRetrySafe: false, outcomeUncertain: true);
            }
            catch (PowerShellProtocolException exception)
            {
                keepWorker = false;
                MarkRecycled();
                infrastructureFailure = true;
                return CreateHostRejection(
                    valid,
                    PowerShellInvocationStatus.Failed,
                    NormalizeErrorCode(exception.ErrorCode, "protocol_invalid"),
                    startedUtc,
                    isRetrySafe: false,
                    outcomeUncertain: true);
            }
            catch (PowerShellWorkerCrashedException)
            {
                keepWorker = false;
                MarkRecycled();
                infrastructureFailure = true;
                return CreateHostRejection(valid, PowerShellInvocationStatus.Failed, "worker_crashed", startedUtc, isRetrySafe: false, outcomeUncertain: true);
            }
            catch (Exception)
            {
                keepWorker = false;
                MarkRecycled();
                infrastructureFailure = true;
                return CreateHostRejection(valid, PowerShellInvocationStatus.Failed, "worker_crashed", startedUtc, isRetrySafe: false, outcomeUncertain: true);
            }

            WorkerResponseInfo response;
            try
            {
                response = PowerShellProtocol.ParseResponseMessage(responseLine);
            }
            catch (PowerShellProtocolException exception)
            {
                keepWorker = false;
                MarkRecycled();
                infrastructureFailure = true;
                return CreateHostRejection(
                    valid,
                    PowerShellInvocationStatus.Failed,
                    NormalizeErrorCode(exception.ErrorCode, "protocol_invalid"),
                    startedUtc,
                    isRetrySafe: false,
                    outcomeUncertain: true);
            }

            if (!ResponseMatches(response, valid))
            {
                keepWorker = false;
                MarkRecycled();
                infrastructureFailure = true;
                return CreateHostRejection(valid, PowerShellInvocationStatus.Failed, "protocol_invalid", startedUtc, isRetrySafe: false, outcomeUncertain: true);
            }

            infrastructureFailure = false;
            switch (response.Status)
            {
                case "Succeeded":
                    if (!PowerShellOutputValidator.Validate(response.Data, valid.Function, out _))
                    {
                        keepWorker = false;
                        MarkRecycled();
                        return CreateHostRejection(
                            valid,
                            PowerShellInvocationStatus.Failed,
                            "output_invalid",
                            startedUtc,
                            isRetrySafe: false,
                            outcomeUncertain: false);
                    }

                    keepWorker = true;
                    return CreateResult(
                        valid.CorrelationId,
                        PowerShellInvocationStatus.Succeeded,
                        response.Data,
                        response.Warnings,
                        null,
                        string.Empty,
                        startedUtc,
                        moduleId,
                        moduleVersion,
                        functionId,
                        outcomeUncertain: false,
                        isRetrySafe: true);

                case "Failed":
                {
                    var errorCode = NormalizeErrorCode(response.ErrorCode, "function_failed");
                    if (IsPolicyBlockedCode(errorCode))
                    {
                        keepWorker = true;
                        return CreateResult(
                            valid.CorrelationId,
                            PowerShellInvocationStatus.Rejected,
                            null,
                            response.Warnings,
                            errorCode,
                            PowerShellProtocol.GetHostSafeMessage(errorCode),
                            startedUtc,
                            moduleId,
                            moduleVersion,
                            functionId,
                            outcomeUncertain: false,
                            isRetrySafe: true);
                    }

                    keepWorker = true;
                    return CreateResult(
                        valid.CorrelationId,
                        PowerShellInvocationStatus.Failed,
                        null,
                        response.Warnings,
                        errorCode,
                        PowerShellProtocol.GetHostSafeMessage(errorCode),
                        startedUtc,
                        moduleId,
                        moduleVersion,
                        functionId,
                        outcomeUncertain: false,
                        isRetrySafe: false);
                }

                case "Rejected":
                {
                    keepWorker = true;
                    var errorCode = NormalizeErrorCode(response.ErrorCode, "request_rejected");
                    return CreateResult(
                        valid.CorrelationId,
                        PowerShellInvocationStatus.Rejected,
                        null,
                        response.Warnings,
                        errorCode,
                        PowerShellProtocol.GetHostSafeMessage(errorCode),
                        startedUtc,
                        moduleId,
                        moduleVersion,
                        functionId,
                        outcomeUncertain: false,
                        isRetrySafe: true);
                }

                default:
                {
                    keepWorker = false;
                    MarkRecycled();
                    var errorCode = NormalizeErrorCode(response.ErrorCode, "invocation_cancelled");
                    return CreateResult(
                        valid.CorrelationId,
                        PowerShellInvocationStatus.Cancelled,
                        null,
                        response.Warnings,
                        errorCode,
                        PowerShellProtocol.GetHostSafeMessage(errorCode),
                        startedUtc,
                        moduleId,
                        moduleVersion,
                        functionId,
                        outcomeUncertain: true,
                        isRetrySafe: false);
                }
            }
        }
        finally
        {
            if (connection is not null)
            {
                var dispose = !keepWorker;
                lock (_sync)
                {
                    _activeWorkers.Remove(connection);
                    if (_busyWorkers > 0)
                    {
                        _busyWorkers--;
                    }

                    if (Volatile.Read(ref _disposed) != 0 || _shutdownCts.IsCancellationRequested || connection.HasExited)
                    {
                        dispose = true;
                    }
                    else if (!dispose)
                    {
                        if (!_idleWorkers.TryGetValue(moduleId, out var stack))
                        {
                            stack = new Stack<PowerShellWorkerConnection>();
                            _idleWorkers.Add(moduleId, stack);
                        }

                        stack.Push(connection);
                    }
                }

                if (dispose)
                {
                    await connection.DisposeAsync().ConfigureAwait(false);
                }
            }

            if (workerSlotsAcquired && Volatile.Read(ref _disposed) == 0)
            {
                _workerSlots.Release();
            }

            ResolveCircuitAdmission(isProbe, infrastructureFailure);
        }

        void MarkRecycled()
        {
            if (workerRecycled)
            {
                return;
            }

            workerRecycled = true;
            lock (_sync)
            {
                _workerRecycleCount++;
            }
        }
    }

    private static bool ResponseMatches(WorkerResponseInfo response, ValidatedPowerShellRequest request) =>
        string.Equals(response.CorrelationId, request.CorrelationId, StringComparison.Ordinal) &&
        string.Equals(response.ModuleId, request.Module.Descriptor.ModuleId, StringComparison.Ordinal) &&
        string.Equals(response.ModuleVersion, request.Module.Descriptor.ModuleVersion, StringComparison.Ordinal) &&
        string.Equals(response.FunctionId, request.Function.FunctionId, StringComparison.Ordinal);

    private static PowerShellInvocationResult CreateHostRejection(
        ValidatedPowerShellRequest request,
        PowerShellInvocationStatus status,
        string errorCode,
        DateTimeOffset startedUtc,
        bool isRetrySafe,
        bool outcomeUncertain = false) =>
        CreateResult(
            request.CorrelationId,
            status,
            null,
            Array.Empty<string>(),
            errorCode,
            PowerShellProtocol.GetHostSafeMessage(errorCode),
            startedUtc,
            request.Module.Descriptor.ModuleId,
            request.Module.Descriptor.ModuleVersion,
            request.Function.FunctionId,
            outcomeUncertain,
            isRetrySafe);

    private static PowerShellInvocationResult CreateResult(
        string correlationId,
        PowerShellInvocationStatus status,
        JsonElement? data,
        IReadOnlyList<string> warnings,
        string? errorCode,
        string safeMessage,
        DateTimeOffset startedUtc,
        string moduleId,
        string moduleVersion,
        string functionId,
        bool outcomeUncertain,
        bool isRetrySafe) =>
        new(
            PowerShellHostContract.CurrentSchemaVersion,
            correlationId,
            status,
            data,
            warnings,
            errorCode,
            safeMessage,
            startedUtc,
            0,
            moduleId,
            moduleVersion,
            functionId,
            outcomeUncertain,
            isRetrySafe);

    private async Task<bool> WaitForWorkerSlotAsync(CancellationToken cancellationToken)
    {
        bool counted;
        lock (_sync)
        {
            if (_waiting >= _queueCapacity)
            {
                return false;
            }

            _waiting++;
            counted = true;
        }

        if (!counted)
        {
            return false;
        }

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _shutdownCts.Token);
            await _workerSlots.WaitAsync(linked.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            lock (_sync)
            {
                _waiting--;
            }
        }
    }

    private async Task<PowerShellWorkerConnection?> TryBorrowIdleWorkerAsync(string moduleId)
    {
        List<PowerShellWorkerConnection> dead = [];
        PowerShellWorkerConnection? result = null;
        lock (_sync)
        {
            if (_idleWorkers.TryGetValue(moduleId, out var stack))
            {
                while (stack.Count > 0)
                {
                    var candidate = stack.Pop();
                    if (candidate.HasExited)
                    {
                        dead.Add(candidate);
                        _workerRecycleCount++;
                        continue;
                    }

                    result = candidate;
                    break;
                }

                if (stack.Count == 0)
                {
                    _idleWorkers.Remove(moduleId);
                }
            }
        }

        foreach (var connection in dead)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }

        return result;
    }

    private bool RegisterActiveWorker(PowerShellWorkerConnection connection)
    {
        lock (_sync)
        {
            if (_disposed != 0)
            {
                return false;
            }

            _activeWorkers.Add(connection);
            _busyWorkers++;
            if (_busyWorkers > _peakConcurrentInvocations)
            {
                _peakConcurrentInvocations = _busyWorkers;
            }

            return true;
        }
    }

    private async Task EvictIdleWorkersForCapacityAsync()
    {
        List<PowerShellWorkerConnection> evicted = [];
        lock (_sync)
        {
            foreach (var moduleEntry in _idleWorkers.ToArray())
            {
                if (moduleEntry.Value.Count == 0)
                {
                    _idleWorkers.Remove(moduleEntry.Key);
                    continue;
                }

                var remaining = new Stack<PowerShellWorkerConnection>();
                while (moduleEntry.Value.Count > 0)
                {
                    var candidate = moduleEntry.Value.Pop();
                    if (candidate.HasExited)
                    {
                        evicted.Add(candidate);
                        _workerRecycleCount++;
                    }
                    else
                    {
                        remaining.Push(candidate);
                    }
                }

                if (remaining.Count == 0)
                {
                    _idleWorkers.Remove(moduleEntry.Key);
                }
                else
                {
                    _idleWorkers[moduleEntry.Key] = remaining;
                }
            }

            while (LiveWorkerCountLocked() >= _maxWorkers)
            {
                PowerShellWorkerConnection? victim = null;
                string? victimKey = null;
                foreach (var moduleEntry in _idleWorkers)
                {
                    if (moduleEntry.Value.Count > 0)
                    {
                        victim = moduleEntry.Value.Pop();
                        victimKey = moduleEntry.Key;
                        break;
                    }
                }

                if (victim is null || victimKey is null)
                {
                    break;
                }

                if (_idleWorkers[victimKey].Count == 0)
                {
                    _idleWorkers.Remove(victimKey);
                }

                if (victim.HasExited)
                {
                    _workerRecycleCount++;
                }
                else
                {
                    evicted.Add(victim);
                }
            }
        }

        foreach (var connection in evicted)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    private List<PowerShellWorkerConnection> EvictModuleWorkers(string moduleId)
    {
        List<PowerShellWorkerConnection> removed = [];
        lock (_sync)
        {
            if (_idleWorkers.TryGetValue(moduleId, out var stack))
            {
                removed.AddRange(stack);
                _idleWorkers.Remove(moduleId);
            }
        }

        return removed;
    }

    private int LiveWorkerCountLocked()
    {
        var count = _activeWorkers.Count;
        foreach (var stack in _idleWorkers.Values)
        {
            count += stack.Count;
        }

        return count;
    }

    private CircuitAdmission TryEnterCircuit(out string? errorCode)
    {
        errorCode = null;
        lock (_sync)
        {
            RefreshCircuitStateLocked();
            if (_circuitState == PowerShellHostCircuitState.Open)
            {
                errorCode = "circuit_open";
                return CircuitAdmission.Open;
            }

            if (_circuitState == PowerShellHostCircuitState.HalfOpen)
            {
                if (_probeInFlight)
                {
                    errorCode = "circuit_half_open";
                    return CircuitAdmission.HalfOpenBusy;
                }

                _probeInFlight = true;
                return CircuitAdmission.Probe;
            }

            return CircuitAdmission.Normal;
        }
    }

    private void ResolveCircuitAdmission(bool isProbe, bool? infrastructureFailure)
    {
        lock (_sync)
        {
            if (isProbe)
            {
                if (infrastructureFailure is null)
                {
                    _probeInFlight = false;
                    return;
                }

                _probeInFlight = false;
                if (infrastructureFailure.Value)
                {
                    _consecutiveInfrastructureFailures++;
                    OpenCircuitLocked();
                }
                else
                {
                    _consecutiveInfrastructureFailures = 0;
                    _circuitState = PowerShellHostCircuitState.Closed;
                    _circuitOpenUntil = default;
                }

                return;
            }

            if (infrastructureFailure is null)
            {
                return;
            }

            if (infrastructureFailure.Value)
            {
                _consecutiveInfrastructureFailures++;
                if (_circuitState == PowerShellHostCircuitState.Closed &&
                    _consecutiveInfrastructureFailures >= _circuitFailureThreshold)
                {
                    OpenCircuitLocked();
                }
            }
            else if (_circuitState == PowerShellHostCircuitState.Closed)
            {
                _consecutiveInfrastructureFailures = 0;
            }
        }
    }

    private void OpenCircuitLocked()
    {
        _circuitState = PowerShellHostCircuitState.Open;
        _circuitOpenUntil = DateTimeOffset.UtcNow + _circuitCooldown;
    }

    private void RefreshCircuitStateLocked()
    {
        if (_circuitState == PowerShellHostCircuitState.Open &&
            DateTimeOffset.UtcNow >= _circuitOpenUntil)
        {
            _circuitState = PowerShellHostCircuitState.HalfOpen;
            _probeInFlight = false;
        }
    }

    private void RecordOutcomeCounters(PowerShellInvocationStatus status)
    {
        lock (_sync)
        {
            switch (status)
            {
                case PowerShellInvocationStatus.Succeeded:
                    _succeededInvocations++;
                    break;
                case PowerShellInvocationStatus.Rejected:
                    _rejectedInvocations++;
                    break;
                default:
                    _failedInvocations++;
                    break;
            }
        }
    }

    private void CompleteOperation()
    {
        TaskCompletionSource<bool>? toSignal = null;
        lock (_sync)
        {
            if (_activeOperations > 0)
            {
                _activeOperations--;
            }

            if (_activeOperations == 0 && _disposeWait is not null)
            {
                toSignal = _disposeWait;
            }
        }

        toSignal?.TrySetResult(true);
    }

    private async Task RecordAuditAsync(PowerShellInvocationResult result)
    {
        if (_auditSink is null)
        {
            return;
        }

        var (status, severity) = result.Status switch
        {
            PowerShellInvocationStatus.Succeeded => (ActivityStatus.Succeeded, ActivitySeverity.Information),
            PowerShellInvocationStatus.Rejected => (ActivityStatus.Denied, ActivitySeverity.Warning),
            PowerShellInvocationStatus.Cancelled => (ActivityStatus.Cancelled, ActivitySeverity.Warning),
            PowerShellInvocationStatus.TimedOut => (ActivityStatus.Failed, ActivitySeverity.Warning),
            _ => (ActivityStatus.Failed, ActivitySeverity.Error)
        };

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["moduleId"] = result.ModuleId,
            ["moduleVersion"] = result.ModuleVersion,
            ["functionId"] = result.FunctionId,
            ["outcomeUncertain"] = result.OutcomeUncertain ? "true" : "false",
            ["isRetrySafe"] = result.IsRetrySafe ? "true" : "false",
            ["warningCount"] = result.Warnings.Count.ToString(CultureInfo.InvariantCulture)
        };
        if (!string.IsNullOrEmpty(result.ErrorCode))
        {
            metadata["errorCode"] = result.ErrorCode;
        }

        var targetSummary = string.IsNullOrEmpty(result.ModuleId) && string.IsNullOrEmpty(result.FunctionId)
            ? "powershell host"
            : $"{result.ModuleId}/{result.FunctionId}";
        var draft = new ActivityEventDraft(
            "powershell",
            "powershell.invocation",
            status,
            severity,
            Actor: "system",
            TargetSummary: targetSummary,
            DurationMs: (long)Math.Round(result.DurationMs),
            Metadata: metadata,
            CorrelationId: result.CorrelationId);

        try
        {
            await _auditSink.RecordAsync(draft, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(2))
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Audit failures are isolated and never change invocation outcomes.
        }
    }

    private bool VerifyWorkerScriptIntegrity()
    {
        try
        {
            var attributes = File.GetAttributes(_workerScriptPath);
            if ((attributes & FileAttributes.ReparsePoint) != 0 || !File.Exists(_workerScriptPath))
            {
                return false;
            }

            var length = new FileInfo(_workerScriptPath).Length;
            if (length <= 0 || length > PowerShellHostContract.MaxModuleFileBytes)
            {
                return false;
            }

            return string.Equals(
                PowerShellModuleCatalog.ComputeSha256(_workerScriptPath),
                _workerScriptSha256,
                StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string NormalizeErrorCode(string? value, string fallback)
    {
        if (!string.IsNullOrEmpty(value) &&
            value.Length <= PowerShellHostContract.MaxIdentifierLength &&
            PowerShellProtocol.IsSafeIdentifier(value))
        {
            return value;
        }

        return fallback;
    }

    private static bool IsPolicyBlockedCode(string errorCode) =>
        errorCode is "child_process_blocked" or "network_blocked" or "script_execution_blocked" or "filesystem_write_blocked" or "system_change_blocked";

    private static int ValidateRange(int value, int minimum, int maximum, string label)
    {
        if (value < minimum || value > maximum)
        {
            throw new PowerShellHostConfigurationException(
                $"{label} must be between {minimum} and {maximum}.");
        }

        return value;
    }

    private static string? ValidateOptionalVersion(string? value)
    {
        if (value is null)
        {
            return null;
        }

        if (!PowerShellProtocol.IsSafeVersion(value))
        {
            throw new PowerShellHostConfigurationException("Required PowerShell version must be a three-part numeric version.");
        }

        return value;
    }

    private static string ResolvePowerShellExecutable(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return ValidateExecutablePath(configuredPath);
        }

        var environmentOverride = Environment.GetEnvironmentVariable("NOVA_PWSH");
        if (!string.IsNullOrWhiteSpace(environmentOverride))
        {
            return ValidateExecutablePath(environmentOverride);
        }

        var pathVariable = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathVariable))
        {
            foreach (var segment in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var trimmed = segment.Trim('"');
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    continue;
                }

                var candidate = Path.Combine(trimmed, OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh");
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }

        throw new PowerShellHostConfigurationException("The approved PowerShell executable could not be located.");
    }

    private static string ValidateExecutablePath(string path)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            throw new PowerShellHostConfigurationException("The approved PowerShell executable path must be absolute.");
        }

        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new PowerShellHostConfigurationException("The approved PowerShell executable does not exist.");
        }

        return fullPath;
    }

    private static (string Path, string Sha256) ResolveWorkerScript(string? configuredPath, string? expectedSha256)
    {
        var path = string.IsNullOrWhiteSpace(configuredPath)
            ? PowerShellHostAssets.DefaultWorkerScriptPath
            : configuredPath;
        if (!Path.IsPathFullyQualified(path))
        {
            throw new PowerShellHostConfigurationException("The worker script path must be absolute.");
        }

        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new PowerShellHostConfigurationException("The worker script does not exist.");
        }

        var attributes = File.GetAttributes(fullPath);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new PowerShellHostConfigurationException("The worker script must not be a reparse point.");
        }

        var length = new FileInfo(fullPath).Length;
        if (length <= 0 || length > PowerShellHostContract.MaxModuleFileBytes)
        {
            throw new PowerShellHostConfigurationException("The worker script size is outside allowed bounds.");
        }

        ValidateUtf8Text(fullPath, "worker script");
        var actualSha256 = PowerShellModuleCatalog.ComputeSha256(fullPath);
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            var normalizedExpected = expectedSha256.Trim().ToLowerInvariant();
            if (normalizedExpected.Length != 64 ||
                !normalizedExpected.All(static character => char.IsAsciiHexDigit(character)))
            {
                throw new PowerShellHostConfigurationException("The worker script SHA-256 must be 64 hexadecimal characters.");
            }

            if (!string.Equals(normalizedExpected, actualSha256, StringComparison.Ordinal))
            {
                throw new PowerShellHostConfigurationException("The worker script SHA-256 does not match the expected value.");
            }
        }

        return (fullPath, actualSha256);
    }

    private static (string Path, bool Owns) ResolveScratchDirectory(string? configuredPath)
    {
        string path;
        bool owns;
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            if (!Path.IsPathFullyQualified(configuredPath))
            {
                throw new PowerShellHostConfigurationException("The scratch directory path must be absolute.");
            }

            path = Path.GetFullPath(configuredPath);
            owns = false;
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                throw new PowerShellHostConfigurationException("The local application data directory is unavailable.");
            }

            path = Path.Combine(localAppData, "NOVA", "powershell-host", Guid.NewGuid().ToString("N"));
            owns = true;
        }

        try
        {
            if (File.Exists(path))
            {
                throw new PowerShellHostConfigurationException("The scratch directory path is a file.");
            }

            Directory.CreateDirectory(path);
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new PowerShellHostConfigurationException("The scratch directory must not be a reparse point.");
            }
        }
        catch (PowerShellHostConfigurationException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new PowerShellHostConfigurationException("The scratch directory could not be prepared.");
        }

        return (path, owns);
    }

    private static void ValidateUtf8Text(string path, string label)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            if (text.Length == 0)
            {
                throw new PowerShellHostConfigurationException($"The {label} is empty.");
            }
        }
        catch (DecoderFallbackException)
        {
            throw new PowerShellHostConfigurationException($"The {label} must be valid UTF-8 text.");
        }
    }

    internal static string SerializeModuleConfiguration(RegisteredPowerShellModule module)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("protocolVersion", PowerShellHostContract.ProtocolVersion);
            writer.WriteString("moduleId", module.Descriptor.ModuleId);
            writer.WriteString("moduleVersion", module.Descriptor.ModuleVersion);
            writer.WriteString("moduleDirectory", module.Descriptor.ModuleDirectory);
            writer.WriteString("manifestFileName", module.Descriptor.ManifestFileName);
            writer.WriteString("scriptFileName", module.Descriptor.ScriptFileName);
            writer.WriteString("manifestSha256", module.ManifestSha256);
            writer.WriteString("scriptSha256", module.ScriptSha256);
            writer.WriteStartArray("functions");
            foreach (var function in module.Functions.Values)
            {
                writer.WriteStartObject();
                writer.WriteString("functionId", function.FunctionId);
                writer.WriteStartArray("parameters");
                foreach (var parameter in function.Parameters)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", parameter.Name);
                    writer.WriteString("kind", parameter.Kind.ToString());
                    writer.WriteBoolean("required", parameter.Required);
                    writer.WriteNumber("minimumStringLength", parameter.MinimumStringLength);
                    writer.WriteNumber("maximumStringLength", parameter.MaximumStringLength);
                    writer.WriteNumber("minimumIntegerValue", parameter.MinimumIntegerValue);
                    writer.WriteNumber("maximumIntegerValue", parameter.MaximumIntegerValue);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        if (stream.Length > PowerShellHostContract.MaxWorkerConfigurationBytes)
        {
            throw new PowerShellHostConfigurationException("Approved module configuration exceeds the worker startup size limit.");
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
    }

    private void CleanupScratchDirectory()
    {
        if (!_ownsScratchDirectory)
        {
            return;
        }

        try
        {
            if (Directory.Exists(_scratchDirectoryPath))
            {
                Directory.Delete(_scratchDirectoryPath, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Scratch cleanup is best-effort and never hides a completed invocation outcome.
        }
    }

    private enum CircuitAdmission
    {
        Normal,
        Probe,
        Open,
        HalfOpenBusy
    }
}



