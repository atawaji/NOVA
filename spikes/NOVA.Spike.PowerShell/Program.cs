using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace NOVA.Spike.PowerShell;

internal static class Program
{
    private const string ModuleId = "nova.spike.echo";
    private const string ModuleVersion = "1.0.0";
    private const int MaxResponseBytes = 65536;

    public static async Task<int> Main(string[] args)
    {
        try
        {
            var repoRoot = FindRepoRoot();
            var moduleDir = Path.GetFullPath(GetOption(args, "--module-dir")
                ?? Path.Combine(repoRoot, "spikes", "NOVA.Spike.PowerShell", "modules", "NovaSpikeModule"));
            var workerPath = Path.GetFullPath(GetOption(args, "--worker")
                ?? Path.Combine(repoRoot, "spikes", "NOVA.Spike.PowerShell", "worker", "NovaSpikeWorker.ps1"));
            var pwshPath = GetOption(args, "--pwsh")
                ?? Environment.GetEnvironmentVariable("NOVA_PWSH")
                ?? "pwsh";
            var iterations = int.TryParse(GetOption(args, "--iterations"), NumberStyles.None, CultureInfo.InvariantCulture, out var parsedIterations)
                ? parsedIterations
                : 25;
            if (iterations < 5 || iterations > 500)
            {
                throw new ArgumentOutOfRangeException(nameof(args), "--iterations must be between 5 and 500.");
            }

            var reportPath = Path.GetFullPath(GetOption(args, "--report")
                ?? Path.Combine(repoRoot, "artifacts", "phase0", "spike-a-report.json"));
            var modulePath = Path.Combine(moduleDir, "NovaSpikeModule.psm1");
            var manifestPath = Path.Combine(moduleDir, "NovaSpikeModule.psd1");
            if (!File.Exists(modulePath) || !File.Exists(manifestPath) || !File.Exists(workerPath))
            {
                throw new FileNotFoundException("Spike A module manifest/script or worker script is missing.", workerPath);
            }

            var moduleHash = ComputeSha256(modulePath);
            var results = new Dictionary<string, object?>();
            var functional = new Dictionary<string, object?>();

            Console.WriteLine($"Spike A PowerShell runtime comparison ({DateTimeOffset.UtcNow:O})");
            Console.WriteLine($"Module: {modulePath}");
            Console.WriteLine($"Worker: {workerPath}");
            Console.WriteLine($"pwsh:   {pwshPath}");

            // Functional proof: in-process typed echo.
            var inProcessEcho = await InvokeFreshInProcessAsync(moduleDir, "functional-inproc-echo", EchoParameters("  NOVA host  ", 2), TimeSpan.FromSeconds(15), CancellationToken.None);
            ProtocolValidator.ValidateResponse(inProcessEcho, "Get-NovaSpikeEcho", "functional-inproc-echo");
            ProtocolValidator.ValidateEcho(inProcessEcho);
            functional["inProcessTypedEchoSucceeded"] = true;
            functional["inProcessStructuredOutputValidated"] = true;
            functional["inProcessEngineVersion"] = typeof(System.Management.Automation.PSObject).Assembly.GetName().Version?.ToString() ?? "unknown";

            // Functional proof: worker typed echo and ready handshake.
            await using (var worker = await WorkerClient.StartAsync(pwshPath, workerPath, moduleDir, moduleHash, TimeSpan.FromSeconds(20), CancellationToken.None))
            {
                functional["workerReady"] = true;
                functional["workerPsVersion"] = worker.PsVersion;
                functional["workerPsEdition"] = worker.PsEdition;
                functional["workerModuleVersion"] = worker.ModuleVersion;
                functional["workerModuleHashVerified"] = string.Equals(worker.ModuleSha256, moduleHash, StringComparison.OrdinalIgnoreCase);

                var workerEcho = await worker.SendAsync(
                    CreateRequest("functional-worker-echo", "Get-NovaSpikeEcho", EchoParameters("  NOVA host  ", 2)),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                ProtocolValidator.ValidateResponse(workerEcho, "Get-NovaSpikeEcho", "functional-worker-echo");
                ProtocolValidator.ValidateEcho(workerEcho);
                functional["workerTypedEchoSucceeded"] = true;
                functional["workerStructuredOutputValidated"] = true;
                functional["protocolMaxResponseBytes"] = MaxResponseBytes;
            }

            // Host input validation: invalid typed input is rejected before any engine call.
            var invalidTypedRejected = false;
            try
            {
                InputValidator.Validate("Get-NovaSpikeEcho", new Dictionary<string, JsonElement>
                {
                    ["text"] = JsonSerializer.SerializeToElement("NOVA"),
                    ["repeat"] = JsonSerializer.SerializeToElement(9),
                });
            }
            catch (InputValidationException ex)
            {
                invalidTypedRejected = ex.ErrorCode == "parameter_invalid_repeat";
            }
            Require(invalidTypedRejected, "Host did not reject invalid typed input.");
            functional["hostRejectsInvalidTypedInput"] = true;

            var rawFunctionRejected = false;
            try
            {
                InputValidator.Validate("Invoke-Expression", new Dictionary<string, JsonElement>());
            }
            catch (InputValidationException ex)
            {
                rawFunctionRejected = ex.ErrorCode == "function_not_allowed";
            }
            Require(rawFunctionRejected, "Host did not reject an unapproved function.");
            functional["hostRejectsUnapprovedFunction"] = true;

            // Worker side validation and protocol abuse checks, followed by a valid echo.
            await using (var worker = await WorkerClient.StartAsync(pwshPath, workerPath, moduleDir, moduleHash, TimeSpan.FromSeconds(20), CancellationToken.None))
            {
                var invalidRaw = await worker.SendRawLineAsync(
                    "{\"schemaVersion\":1,\"correlationId\":\"raw-repeat\",\"moduleId\":\"nova.spike.echo\",\"functionId\":\"Get-NovaSpikeEcho\",\"parameters\":{\"text\":\"NOVA\",\"repeat\":9},\"timeoutMs\":5000}",
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                var invalidRawResult = ProtocolValidator.ParseResponse(invalidRaw);
                Require(invalidRawResult.Status == "Rejected" && invalidRawResult.ErrorCode == "parameter_invalid_repeat",
                    "Worker did not reject invalid typed input.");
                functional["workerRejectsInvalidTypedInput"] = true;

                var unapprovedRaw = await worker.SendRawLineAsync(
                    "{\"schemaVersion\":1,\"correlationId\":\"raw-function\",\"moduleId\":\"nova.spike.echo\",\"functionId\":\"Invoke-Expression\",\"parameters\":{},\"timeoutMs\":5000}",
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                var unapprovedResult = ProtocolValidator.ParseResponse(unapprovedRaw);
                Require(unapprovedResult.Status == "Rejected" && unapprovedResult.ErrorCode == "function_not_allowed",
                    "Worker did not reject an unapproved function.");
                functional["workerRejectsUnapprovedFunction"] = true;

                var rawCommandLine = await worker.SendRawLineAsync(
                    "{\"schemaVersion\":1,\"correlationId\":\"raw-command\",\"moduleId\":\"nova.spike.echo\",\"functionId\":\"Get-NovaSpikeEcho\",\"rawCommand\":\"Remove-Item C:\\\\temp -Recurse\",\"parameters\":{\"text\":\"NOVA\"}}",
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                var rawCommandResult = ProtocolValidator.ParseResponse(rawCommandLine);
                Require(rawCommandResult.Status == "Rejected" && rawCommandResult.ErrorCode == "request_field_not_allowed",
                    "Worker did not reject a raw command field.");
                functional["workerRejectsRawCommandField"] = true;

                var malformedLine = await worker.SendRawLineAsync("{not-json", TimeSpan.FromSeconds(10), CancellationToken.None);
                var malformedResult = ProtocolValidator.ParseResponse(malformedLine);
                Require(malformedResult.Status == "Rejected" && malformedResult.ErrorCode == "invalid_request",
                    "Worker did not reject malformed JSON.");
                functional["workerRejectsMalformedJson"] = true;

                var afterAbuse = await worker.SendAsync(
                    CreateRequest("after-abuse", "Get-NovaSpikeEcho", EchoParameters("NOVA", 1)),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                ProtocolValidator.ValidateResponse(afterAbuse, "Get-NovaSpikeEcho", "after-abuse");
                Require(ProtocolValidator.IsEcho(afterAbuse, "NOVA", 1, 4), "Worker did not recover after rejected requests.");
                functional["workerSurvivesRejectedRequests"] = true;
            }

            // Module hash mismatch must fail closed before the ready line.
            var hashMismatchRejected = false;
            try
            {
                await using var mismatched = await WorkerClient.StartAsync(
                    pwshPath,
                    workerPath,
                    moduleDir,
                    new string('0', 64),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
            }
            catch (WorkerInitializationException ex)
            {
                hashMismatchRejected = ex.ErrorCode == "module_hash_mismatch";
            }
            Require(hashMismatchRejected, "Worker did not reject a module hash mismatch.");
            functional["workerRejectsModuleHashMismatch"] = true;

            // Error isolation: a failed function must not poison later valid invocations.
            await using (var runtime = new InProcessRuntime(moduleDir))
            {
                var failed = await runtime.InvokeAsync(
                    CreateRequest("inproc-failure", "Test-NovaSpikeFailure", FailureParameters("expected spike failure")),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                ProtocolValidator.ValidateResponse(failed, "Test-NovaSpikeFailure", "inproc-failure");
                Require(failed.Status == "Failed" && failed.ErrorCode == "function_failed", "In-process failure was not reported safely.");

                var afterFailure = await runtime.InvokeAsync(
                    CreateRequest("inproc-after-failure", "Get-NovaSpikeEcho", EchoParameters("NOVA", 1)),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                ProtocolValidator.ValidateResponse(afterFailure, "Get-NovaSpikeEcho", "inproc-after-failure");
                Require(ProtocolValidator.IsEcho(afterFailure, "NOVA", 1, 4), "In-process runtime did not recover after a function failure.");
                Require(runtime.IsOpen, "In-process runspace is not open after a function failure.");
            }
            functional["inProcessErrorIsolation"] = true;

            await using (var worker = await WorkerClient.StartAsync(pwshPath, workerPath, moduleDir, moduleHash, TimeSpan.FromSeconds(20), CancellationToken.None))
            {
                var failed = await worker.SendAsync(
                    CreateRequest("worker-failure", "Test-NovaSpikeFailure", FailureParameters("expected spike failure")),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                ProtocolValidator.ValidateResponse(failed, "Test-NovaSpikeFailure", "worker-failure");
                Require(failed.Status == "Failed" && failed.ErrorCode == "function_failed", "Worker failure was not reported safely.");

                var afterFailure = await worker.SendAsync(
                    CreateRequest("worker-after-failure", "Get-NovaSpikeEcho", EchoParameters("NOVA", 1)),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                ProtocolValidator.ValidateResponse(afterFailure, "Get-NovaSpikeEcho", "worker-after-failure");
                Require(ProtocolValidator.IsEcho(afterFailure, "NOVA", 1, 4), "Worker did not recover after a function failure.");
                Require(!worker.HasExited, "Worker exited after a function failure.");
                functional["workerErrorIsolation"] = true;
            }

            // Cancellation and timeout behaviour for in-process runspaces.
            await using (var runtime = new InProcessRuntime(moduleDir))
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                var sw = Stopwatch.StartNew();
                var cancelled = await runtime.InvokeAsync(
                    CreateRequest("inproc-cancel", "Test-NovaSpikeSlow", SlowParameters(5000)),
                    TimeSpan.FromSeconds(10),
                    cts.Token);
                sw.Stop();
                Require(cancelled.Status == "Cancelled", "In-process slow invocation was not cancelled.");
                Require(sw.ElapsedMilliseconds < 3000, "In-process cancellation did not interrupt the slow function promptly.");
                functional["inProcessCancellation"] = true;
                functional["inProcessCancellationElapsedMs"] = Round(sw.Elapsed.TotalMilliseconds);

                await using var postRuntime = new InProcessRuntime(moduleDir);
                var post = await postRuntime.InvokeAsync(
                    CreateRequest("inproc-post-cancel", "Get-NovaSpikeEcho", EchoParameters("NOVA", 1)),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                ProtocolValidator.ValidateResponse(post, "Get-NovaSpikeEcho", "inproc-post-cancel");
                Require(ProtocolValidator.IsEcho(post, "NOVA", 1, 4), "A fresh runspace failed after cancellation.");
                functional["inProcessFreshRunspaceAfterCancellation"] = true;
            }

            // Cancellation for worker: host kills the process tree and recycles with a fresh worker.
            await using (var worker = await WorkerClient.StartAsync(pwshPath, workerPath, moduleDir, moduleHash, TimeSpan.FromSeconds(20), CancellationToken.None))
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                var sw = Stopwatch.StartNew();
                HostResult cancelled;
                try
                {
                    cancelled = await worker.SendAsync(
                        CreateRequest("worker-cancel", "Test-NovaSpikeSlow", SlowParameters(5000)),
                        TimeSpan.FromSeconds(10),
                        cts.Token);
                }
                catch (OperationCanceledException)
                {
                    cancelled = HostResult.Cancelled("worker-cancel", "Test-NovaSpikeSlow", "cancelled", "Cancelled by the caller.");
                }
                sw.Stop();
                Require(cancelled.Status == "Cancelled", "Worker slow invocation was not cancelled.");
                Require(sw.ElapsedMilliseconds < 3000, "Worker cancellation did not terminate promptly.");
                functional["workerCancellation"] = true;
                functional["workerCancellationElapsedMs"] = Round(sw.Elapsed.TotalMilliseconds);
                functional["workerKilledOnCancellation"] = worker.HasExited;
                Require(worker.HasExited, "Worker process was not terminated on cancellation.");
            }

            await using (var recycled = await WorkerClient.StartAsync(pwshPath, workerPath, moduleDir, moduleHash, TimeSpan.FromSeconds(20), CancellationToken.None))
            {
                var post = await recycled.SendAsync(
                    CreateRequest("worker-post-cancel", "Get-NovaSpikeEcho", EchoParameters("NOVA", 1)),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                ProtocolValidator.ValidateResponse(post, "Get-NovaSpikeEcho", "worker-post-cancel");
                Require(ProtocolValidator.IsEcho(post, "NOVA", 1, 4), "A fresh worker failed after cancellation.");
                functional["workerRecycledAfterCancellation"] = true;
            }

            // Worker timeout: host-side deadline terminates the process.
            await using (var timeoutWorker = await WorkerClient.StartAsync(pwshPath, workerPath, moduleDir, moduleHash, TimeSpan.FromSeconds(20), CancellationToken.None))
            {
                var sw = Stopwatch.StartNew();
                var timedOut = false;
                try
                {
                    await timeoutWorker.SendAsync(
                        CreateRequest("worker-timeout", "Test-NovaSpikeSlow", SlowParameters(5000)),
                        TimeSpan.FromMilliseconds(250),
                        CancellationToken.None);
                }
                catch (TimeoutException)
                {
                    timedOut = true;
                }
                sw.Stop();
                Require(timedOut, "Worker timeout deadline did not fire.");
                Require(timeoutWorker.HasExited, "Worker was not terminated after timeout.");
                functional["workerTimeout"] = true;
                functional["workerTimeoutElapsedMs"] = Round(sw.Elapsed.TotalMilliseconds);
            }

            // In-process timeout via caller cancellation token deadline.
            await using (var timeoutRuntime = new InProcessRuntime(moduleDir))
            {
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                var sw = Stopwatch.StartNew();
                var timedOut = await timeoutRuntime.InvokeAsync(
                    CreateRequest("inproc-timeout", "Test-NovaSpikeSlow", SlowParameters(5000)),
                    TimeSpan.FromSeconds(10),
                    timeoutCts.Token);
                sw.Stop();
                Require(timedOut.Status == "Cancelled", "In-process timeout did not cancel the slow function.");
                functional["inProcessTimeout"] = true;
                functional["inProcessTimeoutElapsedMs"] = Round(sw.Elapsed.TotalMilliseconds);
            }

            // Measurements: cold start includes clean runspace/worker, import and one validated call.
            var inProcessCold = new List<double>();
            for (var i = 0; i < 3; i++)
            {
                var correlationId = $"cold-inproc-{i}";
                var sw = Stopwatch.StartNew();
                await using var runtime = new InProcessRuntime(moduleDir);
                var echo = await runtime.InvokeAsync(
                    CreateRequest(correlationId, "Get-NovaSpikeEcho", EchoParameters("NOVA host", 2)),
                    TimeSpan.FromSeconds(15),
                    CancellationToken.None);
                sw.Stop();
                ProtocolValidator.ValidateResponse(echo, "Get-NovaSpikeEcho", correlationId);
                Require(ProtocolValidator.IsEcho(echo, "NOVA host", 2, 18), "Cold in-process echo validation failed.");
                inProcessCold.Add(sw.Elapsed.TotalMilliseconds);
            }

            var inProcessWarm = new List<double>();
            double inProcessWorkingSetMb;
            double inProcessManagedDeltaMb;
            var hostProcess = Process.GetCurrentProcess();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var managedBefore = GC.GetTotalMemory(true);
            var workingSetBeforeMb = Round(hostProcess.WorkingSet64 / 1048576.0);
            await using (var runtime = new InProcessRuntime(moduleDir))
            {
                var warmup = await runtime.InvokeAsync(
                    CreateRequest("warmup-inproc", "Get-NovaSpikeEcho", EchoParameters("NOVA host", 2)),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                ProtocolValidator.ValidateResponse(warmup, "Get-NovaSpikeEcho", "warmup-inproc");
                for (var i = 0; i < iterations; i++)
                {
                    var correlationId = FormattableString.Invariant($"warm-inproc-{i}");
                    var sw = Stopwatch.StartNew();
                    var echo = await runtime.InvokeAsync(
                        CreateRequest(correlationId, "Get-NovaSpikeEcho", EchoParameters("NOVA host", 2)),
                        TimeSpan.FromSeconds(10),
                        CancellationToken.None);
                    sw.Stop();
                    ProtocolValidator.ValidateResponse(echo, "Get-NovaSpikeEcho", correlationId);
                    Require(ProtocolValidator.IsEcho(echo, "NOVA host", 2, 18), "Warm in-process echo validation failed.");
                    inProcessWarm.Add(sw.Elapsed.TotalMilliseconds);
                }
                inProcessWorkingSetMb = Round(hostProcess.WorkingSet64 / 1048576.0, 2);
                inProcessManagedDeltaMb = Round((GC.GetTotalMemory(false) - managedBefore) / 1048576.0, 2);
            }
            var inProcessWorkingSetDeltaMb = Round(inProcessWorkingSetMb - workingSetBeforeMb, 2);

            var workerCold = new List<double>();
            for (var i = 0; i < 3; i++)
            {
                var correlationId = $"cold-worker-{i}";
                var sw = Stopwatch.StartNew();
                await using var worker = await WorkerClient.StartAsync(pwshPath, workerPath, moduleDir, moduleHash, TimeSpan.FromSeconds(20), CancellationToken.None);
                var echo = await worker.SendAsync(
                    CreateRequest(correlationId, "Get-NovaSpikeEcho", EchoParameters("NOVA host", 2)),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                sw.Stop();
                ProtocolValidator.ValidateResponse(echo, "Get-NovaSpikeEcho", correlationId);
                Require(ProtocolValidator.IsEcho(echo, "NOVA host", 2, 18), "Cold worker echo validation failed.");
                workerCold.Add(sw.Elapsed.TotalMilliseconds);
            }

            var workerWarm = new List<double>();
            double workerWorkingSetMb;
            double workerPrivateMb;
            string workerVersion;
            await using (var worker = await WorkerClient.StartAsync(pwshPath, workerPath, moduleDir, moduleHash, TimeSpan.FromSeconds(20), CancellationToken.None))
            {
                workerVersion = worker.PsVersion;
                var warmup = await worker.SendAsync(
                    CreateRequest("warmup-worker", "Get-NovaSpikeEcho", EchoParameters("NOVA host", 2)),
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None);
                ProtocolValidator.ValidateResponse(warmup, "Get-NovaSpikeEcho", "warmup-worker");
                for (var i = 0; i < iterations; i++)
                {
                    var correlationId = FormattableString.Invariant($"warm-worker-{i}");
                    var sw = Stopwatch.StartNew();
                    var echo = await worker.SendAsync(
                        CreateRequest(correlationId, "Get-NovaSpikeEcho", EchoParameters("NOVA host", 2)),
                        TimeSpan.FromSeconds(10),
                        CancellationToken.None);
                    sw.Stop();
                    ProtocolValidator.ValidateResponse(echo, "Get-NovaSpikeEcho", correlationId);
                    Require(ProtocolValidator.IsEcho(echo, "NOVA host", 2, 18), "Warm worker echo validation failed.");
                    workerWarm.Add(sw.Elapsed.TotalMilliseconds);
                }
                workerWorkingSetMb = worker.WorkingSetMb;
                workerPrivateMb = worker.PrivateMemoryMb;
            }

            results["toolchain"] = new Dictionary<string, object?>
            {
                ["dotnetRuntime"] = Environment.Version.ToString(),
                ["osVersion"] = Environment.OSVersion.VersionString,
                ["processArchitecture"] = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                ["osArchitecture"] = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
                ["inProcessPowerShellEngineVersion"] = typeof(System.Management.Automation.PSObject).Assembly.GetName().Version?.ToString(),
                ["workerPowerShellVersion"] = workerVersion,
            };
            results["protocol"] = new Dictionary<string, object?>
            {
                ["schemaVersion"] = 1,
                ["transport"] = "stdin/stdout UTF-8 JSON lines; no network listener",
                ["maxLineBytes"] = MaxResponseBytes,
                ["moduleId"] = ModuleId,
                ["moduleVersion"] = ModuleVersion,
                ["moduleSha256"] = moduleHash,
                ["allowedFunctions"] = new[] { "Get-NovaSpikeEcho", "Test-NovaSpikeSlow", "Test-NovaSpikeFailure" },
                ["rawCommandsAccepted"] = false,
            };
            results["functional"] = functional;
            results["measurements"] = new Dictionary<string, object?>
            {
                ["iterations"] = iterations,
                ["inProcess"] = new Dictionary<string, object?>
                {
                    ["coldStartMs"] = Stats(inProcessCold),
                    ["warmInvocationMs"] = Stats(inProcessWarm),
                    ["workingSetMbAfterWarm"] = inProcessWorkingSetMb,
                    ["workingSetDeltaMb"] = inProcessWorkingSetDeltaMb,
                    ["managedHeapDeltaMb"] = inProcessManagedDeltaMb,
                    ["isolation"] = "In-process runspace inside the host process; no OS process boundary for crash isolation.",
                },
                ["worker"] = new Dictionary<string, object?>
                {
                    ["coldStartMs"] = Stats(workerCold),
                    ["warmInvocationMs"] = Stats(workerWarm),
                    ["workingSetMbAfterWarm"] = workerWorkingSetMb,
                    ["privateMemoryMbAfterWarm"] = workerPrivateMb,
                    ["isolation"] = "Out-of-process worker; cancellation/timeout kills the worker process tree and a fresh worker is started.",
                },
            };

            var functionalFailed = functional.Values.OfType<bool>().Any(v => !v);
            if (functionalFailed)
            {
                throw new InvalidOperationException("One or more Spike A functional checks failed.");
            }

            var report = new Dictionary<string, object?>
            {
                ["spike"] = "A - PowerShell runtime strategy",
                ["schemaVersion"] = 1,
                ["generatedUtc"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["command"] = Environment.CommandLine,
                ["results"] = results,
                ["recommendation"] = "Use an out-of-process PowerShell worker as the production default because cancellation/timeout and crash/error isolation are process boundaries; retain the in-process SDK path only where measured latency or packaging justifies it, never for untrusted modules.",
            };

            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            }) + Environment.NewLine);

            var inprocStats = Stats(inProcessCold);
            var inprocWarmStats = Stats(inProcessWarm);
            var workerColdStats = Stats(workerCold);
            var workerWarmStats = Stats(workerWarm);
            Console.WriteLine($"In-process cold median: {inprocStats["medianMs"]} ms; warm median: {inprocWarmStats["medianMs"]} ms; p95: {inprocWarmStats["p95Ms"]} ms; working set: {inProcessWorkingSetMb} MB");
            Console.WriteLine($"Worker cold median:     {workerColdStats["medianMs"]} ms; warm median: {workerWarmStats["medianMs"]} ms; p95: {workerWarmStats["p95Ms"]} ms; working set: {workerWorkingSetMb} MB");
            Console.WriteLine($"Report: {reportPath}");
            Console.WriteLine("SPIKE A PASS");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SPIKE A FAIL: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static HostRequest CreateRequest(string correlationId, string functionId, Dictionary<string, object?> parameters) =>
        new()
        {
            CorrelationId = correlationId,
            ModuleId = ModuleId,
            FunctionId = functionId,
            Parameters = parameters,
            TimeoutMs = 10000,
        };

    private static Dictionary<string, object?> EchoParameters(string text, int repeat)
    {
        var input = new Dictionary<string, JsonElement>
        {
            ["text"] = JsonSerializer.SerializeToElement(text),
        };
        if (repeat != 1)
        {
            input["repeat"] = JsonSerializer.SerializeToElement(repeat);
        }
        return new Dictionary<string, object?>(InputValidator.Validate("Get-NovaSpikeEcho", input));
    }

    private static Dictionary<string, object?> SlowParameters(int delayMilliseconds) =>
        new Dictionary<string, object?>(InputValidator.Validate("Test-NovaSpikeSlow", new Dictionary<string, JsonElement>
        {
            ["delayMilliseconds"] = JsonSerializer.SerializeToElement(delayMilliseconds),
        }));

    private static Dictionary<string, object?> FailureParameters(string message)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Length > 200)
        {
            throw new ArgumentException("Invalid failure test message.", nameof(message));
        }
        return new Dictionary<string, object?> { ["message"] = message };
    }

    private static async Task<HostResult> InvokeFreshInProcessAsync(
        string moduleDir,
        string correlationId,
        Dictionary<string, object?> parameters,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        await using var runtime = new InProcessRuntime(moduleDir);
        return await runtime.InvokeAsync(CreateRequest(correlationId, "Get-NovaSpikeEcho", parameters), timeout, timeoutCts.Token);
    }

    private static Dictionary<string, object?> Stats(IReadOnlyList<double> samples)
    {
        var sorted = samples.OrderBy(v => v).ToArray();
        var p95Index = Math.Clamp((int)Math.Ceiling(0.95 * sorted.Length) - 1, 0, sorted.Length - 1);
        return new Dictionary<string, object?>
        {
            ["samples"] = samples.Select(v => Round(v)).ToArray(),
            ["minMs"] = Round(sorted[0]),
            ["medianMs"] = Round(Median(sorted)),
            ["p95Ms"] = Round(sorted[p95Index]),
            ["maxMs"] = Round(sorted[^1]),
            ["meanMs"] = Round(sorted.Average()),
        };
    }

    private static double Median(IReadOnlyList<double> sorted)
    {
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2.0 : sorted[middle];
    }

    private static double Round(double value, int digits = 3) => Math.Round(value, digits, MidpointRounding.AwayFromZero);

    private static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string FindRepoRoot()
    {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(Path.GetFullPath(start));
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "NOVA.sln")))
                {
                    return directory.FullName;
                }
                directory = directory.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate the NOVA repository root.");
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], name, StringComparison.Ordinal))
            {
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException($"Option {name} requires a value.");
                }
                return args[i + 1];
            }
        }
        return null;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
