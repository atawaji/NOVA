using System.ComponentModel;
using System.Diagnostics;
using NOVA.Contracts.Windows;

namespace NOVA.Windows;

/// <summary>Starts an already-validated executable without shell execution or arguments.</summary>
internal interface IApplicationProcessLauncher
{
    bool Start(string executablePath);
}

internal sealed class DefaultApplicationProcessLauncher : IApplicationProcessLauncher
{
    public bool Start(string executablePath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo);
        return process is not null;
    }
}

/// <summary>
/// Application lifecycle adapter that launches one already-resolved executable
/// target. Raw command lines, arguments, shell execution and script fragments are
/// rejected; only existing absolute <c>.exe</c> files are accepted.
/// </summary>
public sealed class WindowsApplicationLifecycleAdapter : IApplicationLifecycleAdapter
{
    private readonly IWindowsPlatformProbe _probe;
    private readonly IApplicationProcessLauncher _launcher;

    /// <summary>Creates an adapter over the current process host.</summary>
    public WindowsApplicationLifecycleAdapter()
        : this(new DefaultWindowsPlatformProbe(), new DefaultApplicationProcessLauncher())
    {
    }

    internal WindowsApplicationLifecycleAdapter(
        IWindowsPlatformProbe probe,
        IApplicationProcessLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(launcher);
        _probe = probe;
        _launcher = launcher;
    }

    /// <inheritdoc />
    public Task<ApplicationLaunchResult> LaunchAsync(
        ApplicationLaunchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(new ApplicationLaunchResult
            {
                Outcome = WindowsAdapterOutcome.Cancelled("The application launch was cancelled.")
            });
        }

        if (!_probe.IsWindows)
        {
            return Task.FromResult(new ApplicationLaunchResult
            {
                Outcome = WindowsAdapterOutcome.Unsupported(
                    WindowsAdapterErrorCodes.UnsupportedPlatform,
                    "Application launch is only available on Windows.")
            });
        }

        var applicationId = WindowsAdapterRules.NormalizeIdentifier(request.ApplicationId);
        var executablePath = WindowsAdapterRules.NormalizeAbsolutePath(
            request.ExecutablePath,
            WindowsIntegrationContract.MaxPathLength);
        if (applicationId is null
            || executablePath is null
            || !string.Equals(Path.GetExtension(executablePath), ".exe", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(executablePath)
            || Directory.Exists(executablePath))
        {
            return Task.FromResult(new ApplicationLaunchResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.InvalidRequest,
                    "The application launch target is not a valid existing executable file.")
            });
        }

        try
        {
            var started = _launcher.Start(executablePath);
            if (!started)
            {
                return Task.FromResult(new ApplicationLaunchResult
                {
                    Outcome = WindowsAdapterOutcome.Failure(
                        WindowsAdapterErrorCodes.LaunchFailed,
                        "The application did not start."),
                    ApplicationId = applicationId
                });
            }

            return Task.FromResult(new ApplicationLaunchResult
            {
                Outcome = WindowsAdapterOutcome.Success("The application launch was accepted."),
                Launched = true,
                ApplicationId = applicationId
            });
        }
        catch (Exception exception) when (exception is Win32Exception
            or InvalidOperationException
            or UnauthorizedAccessException)
        {
            return Task.FromResult(new ApplicationLaunchResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.LaunchFailed,
                    "The application could not be started."),
                ApplicationId = applicationId
            });
        }
        catch (Exception)
        {
            return Task.FromResult(new ApplicationLaunchResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.OsError,
                    "The application launch failed unexpectedly."),
                ApplicationId = applicationId
            });
        }
    }
}
