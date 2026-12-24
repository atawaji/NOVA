using NOVA.Contracts.Windows;
using Xunit;

namespace NOVA.Windows.Tests;

public sealed class WindowsApplicationLifecycleAdapterTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Launch_accepts_existing_absolute_executable_via_launcher()
    {
        var executable = _temp.CreateFile("sample.exe");
        var launcher = new FakeApplicationProcessLauncher();
        var probe = new FakeWindowsPlatformProbe();
        var adapter = new WindowsApplicationLifecycleAdapter(probe, launcher);

        var result = await adapter.LaunchAsync(new ApplicationLaunchRequest("notepad", executable));

        Assert.True(result.Outcome.IsSuccess);
        Assert.True(result.Launched);
        Assert.Equal("notepad", result.ApplicationId);
        Assert.Single(launcher.StartedPaths);
        Assert.Equal(Path.GetFullPath(executable), launcher.StartedPaths[0]);
    }

    [Fact]
    public async Task Launch_never_accepts_command_arguments_or_shell_fragments()
    {
        var executable = _temp.CreateFile("sample.exe");
        var launcher = new FakeApplicationProcessLauncher();
        var adapter = new WindowsApplicationLifecycleAdapter(new FakeWindowsPlatformProbe(), launcher);

        var withArguments = await adapter.LaunchAsync(
            new ApplicationLaunchRequest("notepad", $"\"{executable}\" /c calc"));
        var withSeparator = await adapter.LaunchAsync(
            new ApplicationLaunchRequest("notepad", executable + " && whoami"));
        var withControl = await adapter.LaunchAsync(
            new ApplicationLaunchRequest("notepad", executable + "\n"));
        var badId = await adapter.LaunchAsync(
            new ApplicationLaunchRequest("..\\notepad", executable));

        Assert.Equal(WindowsAdapterStatus.Failed, withArguments.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, withArguments.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, withSeparator.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, withControl.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, badId.Outcome.ErrorCode);
        Assert.Empty(launcher.StartedPaths);
    }

    [Fact]
    public async Task Launch_rejects_missing_relative_directory_and_non_executable_paths()
    {
        var executable = _temp.CreateFile("sample.exe");
        var directory = _temp.CreateDirectory("folder.exe");
        var textFile = _temp.CreateFile("notes.txt");
        var launcher = new FakeApplicationProcessLauncher();
        var adapter = new WindowsApplicationLifecycleAdapter(new FakeWindowsPlatformProbe(), launcher);

        var missing = await adapter.LaunchAsync(
            new ApplicationLaunchRequest("notepad", Path.Combine(_temp.Path, "missing.exe")));
        var relative = await adapter.LaunchAsync(
            new ApplicationLaunchRequest("notepad", "sample.exe"));
        var folder = await adapter.LaunchAsync(
            new ApplicationLaunchRequest("notepad", directory));
        var nonExe = await adapter.LaunchAsync(
            new ApplicationLaunchRequest("notepad", textFile));
        var blank = await adapter.LaunchAsync(
            new ApplicationLaunchRequest(" ", executable));
        var tooLong = await adapter.LaunchAsync(
            new ApplicationLaunchRequest("notepad", Path.Combine(_temp.Path, new string('a', 300) + ".exe")));

        foreach (var result in new[] { missing, relative, folder, nonExe, blank, tooLong })
        {
            Assert.Equal(WindowsAdapterStatus.Failed, result.Outcome.Status);
            Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, result.Outcome.ErrorCode);
            Assert.False(result.Launched);
        }

        Assert.Empty(launcher.StartedPaths);
    }

    [Fact]
    public async Task Launch_returns_cancelled_before_start_when_token_cancelled()
    {
        var executable = _temp.CreateFile("sample.exe");
        var launcher = new FakeApplicationProcessLauncher();
        var adapter = new WindowsApplicationLifecycleAdapter(new FakeWindowsPlatformProbe(), launcher);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await adapter.LaunchAsync(
            new ApplicationLaunchRequest("notepad", executable),
            cancellation.Token);

        Assert.Equal(WindowsAdapterStatus.Cancelled, result.Outcome.Status);
        Assert.False(result.Launched);
        Assert.Empty(launcher.StartedPaths);
    }

    [Fact]
    public async Task Launch_returns_unsupported_on_non_windows_host()
    {
        var executable = _temp.CreateFile("sample.exe");
        var launcher = new FakeApplicationProcessLauncher();
        var adapter = new WindowsApplicationLifecycleAdapter(
            new FakeWindowsPlatformProbe { IsWindows = false },
            launcher);

        var result = await adapter.LaunchAsync(new ApplicationLaunchRequest("notepad", executable));

        Assert.Equal(WindowsAdapterStatus.Unsupported, result.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.UnsupportedPlatform, result.Outcome.ErrorCode);
        Assert.Empty(launcher.StartedPaths);
    }

    [Fact]
    public async Task Launcher_failures_are_mapped_without_leaking_details()
    {
        var executable = _temp.CreateFile("sample.exe");
        var adapter = new WindowsApplicationLifecycleAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeApplicationProcessLauncher
            {
                OnStart = _ => throw new System.ComponentModel.Win32Exception("secret system detail")
            });

        var result = await adapter.LaunchAsync(new ApplicationLaunchRequest("notepad", executable));

        Assert.Equal(WindowsAdapterStatus.Failed, result.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.LaunchFailed, result.Outcome.ErrorCode);
        Assert.DoesNotContain("secret", result.Outcome.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Launcher_null_process_is_reported_as_failure()
    {
        var executable = _temp.CreateFile("sample.exe");
        var adapter = new WindowsApplicationLifecycleAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeApplicationProcessLauncher { OnStart = _ => false });

        var result = await adapter.LaunchAsync(new ApplicationLaunchRequest("notepad", executable));

        Assert.Equal(WindowsAdapterStatus.Failed, result.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.LaunchFailed, result.Outcome.ErrorCode);
        Assert.False(result.Launched);
    }

    [Fact]
    public async Task Unexpected_launcher_exception_is_redacted()
    {
        var executable = _temp.CreateFile("sample.exe");
        var adapter = new WindowsApplicationLifecycleAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeApplicationProcessLauncher { OnStart = _ => throw new InvalidCastException("raw secret") });

        var result = await adapter.LaunchAsync(new ApplicationLaunchRequest("notepad", executable));

        Assert.Equal(WindowsAdapterStatus.Failed, result.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.OsError, result.Outcome.ErrorCode);
        Assert.DoesNotContain("secret", result.Outcome.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Null_request_is_rejected()
    {
        var adapter = new WindowsApplicationLifecycleAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeApplicationProcessLauncher());
        await Assert.ThrowsAsync<ArgumentNullException>(() => adapter.LaunchAsync(null!));
    }
}
