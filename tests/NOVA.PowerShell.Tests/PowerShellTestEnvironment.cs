using System.Diagnostics;
using NOVA.Contracts.Automation;
using Xunit;

namespace NOVA.PowerShell.Tests;

internal sealed class PowerShellTestEnvironment : IAsyncDisposable
{
    private PowerShellTestEnvironment()
    {
        PowerShellPath = FindPowerShellExecutable();
        PowerShellVersion = ReadPowerShellVersion(PowerShellPath);
        ScratchDirectory = Path.Combine(
            Path.GetTempPath(),
            "nova-powershell-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(ScratchDirectory);
        AssetRoot = AppContext.BaseDirectory;
    }

    public string PowerShellPath { get; }
    public string PowerShellVersion { get; }
    public string ScratchDirectory { get; }
    public string AssetRoot { get; }

    public static PowerShellTestEnvironment Create() => new();

    public ApprovedPowerShellModule ProbeModule => PowerShellHostAssets.GetPackagedProbeModule(AssetRoot);

    public PowerShellHostOptions CreateOptions(
        int maxWorkers = 1,
        int queueCapacity = 8,
        int defaultTimeoutMilliseconds = 8000,
        int startupTimeoutMilliseconds = 10000,
        int circuitFailureThreshold = 3,
        int circuitCooldownSeconds = 1,
        string? requiredPowerShellVersion = null,
        bool acceptAnyPowerShellVersion = false,
        string? workerScriptPath = null,
        string? workerScriptSha256 = null,
        string? powerShellExecutablePath = null) =>
        new()
        {
            PowerShellExecutablePath = powerShellExecutablePath ?? PowerShellPath,
            WorkerScriptPath = workerScriptPath ?? PowerShellHostAssets.DefaultWorkerScriptPath,
            WorkerScriptSha256 = workerScriptSha256,
            ScratchDirectoryPath = ScratchDirectory,
            RequiredPowerShellVersion = acceptAnyPowerShellVersion ? null : (requiredPowerShellVersion ?? PowerShellVersion),
            MaxWorkers = maxWorkers,
            QueueCapacity = queueCapacity,
            DefaultTimeoutMilliseconds = defaultTimeoutMilliseconds,
            WorkerStartupTimeoutMilliseconds = startupTimeoutMilliseconds,
            CircuitFailureThreshold = circuitFailureThreshold,
            CircuitCooldownSeconds = circuitCooldownSeconds
        };

    public PowerShellHost CreateProbeHost(
        IPowerShellHostAuditSink? auditSink = null,
        int maxWorkers = 1,
        int queueCapacity = 8,
        int defaultTimeoutMilliseconds = 8000,
        int startupTimeoutMilliseconds = 10000,
        int circuitFailureThreshold = 3,
        int circuitCooldownSeconds = 1,
        string? requiredPowerShellVersion = null,
        bool acceptAnyPowerShellVersion = false,
        string? workerScriptPath = null,
        string? workerScriptSha256 = null) =>
        new(
            CreateOptions(
                maxWorkers,
                queueCapacity,
                defaultTimeoutMilliseconds,
                startupTimeoutMilliseconds,
                circuitFailureThreshold,
                circuitCooldownSeconds,
                requiredPowerShellVersion,
                acceptAnyPowerShellVersion,
                workerScriptPath,
                workerScriptSha256),
            [ProbeModule],
            auditSink);

    public static PowerShellInvocationRequest ProbeRequest(
        string functionId,
        Dictionary<string, PowerShellParameterValue>? parameters = null,
        int? timeoutMilliseconds = null,
        string? correlationId = null) =>
        new(
            PowerShellHostAssets.PackagedProbeModuleId,
            functionId,
            parameters ?? new Dictionary<string, PowerShellParameterValue>(StringComparer.Ordinal),
            timeoutMilliseconds,
            correlationId);

    public static Dictionary<string, PowerShellParameterValue> Parameters(
        params (string Name, PowerShellParameterValue Value)[] values)
    {
        var dictionary = new Dictionary<string, PowerShellParameterValue>(StringComparer.Ordinal);
        foreach (var (name, value) in values)
        {
            dictionary.Add(name, value);
        }

        return dictionary;
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            if (Directory.Exists(ScratchDirectory))
            {
                Directory.Delete(ScratchDirectory, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Test scratch cleanup is best-effort.
        }

        return ValueTask.CompletedTask;
    }

    public static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds = 5000)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.ElapsedMilliseconds > timeoutMilliseconds)
            {
                Assert.Fail("Timed out waiting for the expected host state.");
            }

            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    public static string FindPowerShellExecutable()
    {
        var configured = Environment.GetEnvironmentVariable("NOVA_PWSH");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return Path.GetFullPath(configured);
        }

        var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var segment in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = Path.Combine(segment.Trim('"'), OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh");
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        throw new InvalidOperationException(
            "PowerShell 7 was not found for host tests. Set NOVA_PWSH to an approved PowerShell 7 executable.");
    }

    public static string ReadPowerShellVersion(string executablePath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "$PSVersionTable.PSVersion.ToString()" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start PowerShell to read its version.");
        var output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit(10000);
        if (process.ExitCode != 0 || !Version.TryParse(output, out var version) || version.Major != 7)
        {
            throw new InvalidOperationException("The configured test PowerShell runtime is not a valid PowerShell 7 Core runtime.");
        }

        return output;
    }
}
