using NOVA.Contracts.Windows;
using Xunit;

namespace NOVA.Windows.Tests;

public sealed class WindowsShellIntegrationAdapterTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task GetKnownFolder_resolves_existing_known_folder()
    {
        var desktop = _temp.CreateDirectory("Desktop");
        var folders = new FakeKnownFolderResolver().Set(WindowsKnownFolder.Desktop, desktop);
        var adapter = new WindowsShellIntegrationAdapter(
            new FakeWindowsPlatformProbe(),
            folders,
            new FakeShellFolderOpener());

        var result = await adapter.GetKnownFolderAsync(new KnownFolderRequest(WindowsKnownFolder.Desktop));

        Assert.True(result.Outcome.IsSuccess);
        Assert.Equal(WindowsKnownFolder.Desktop, result.Folder);
        Assert.Equal(Path.GetFullPath(desktop), result.Path);
    }

    [Fact]
    public async Task GetKnownFolder_reports_missing_invalid_and_unsupported()
    {
        var folders = new FakeKnownFolderResolver()
            .Set(WindowsKnownFolder.Documents, null)
            .Set(WindowsKnownFolder.Pictures, "relative\\path");
        var adapter = new WindowsShellIntegrationAdapter(
            new FakeWindowsPlatformProbe(),
            folders,
            new FakeShellFolderOpener());

        var missing = await adapter.GetKnownFolderAsync(new KnownFolderRequest(WindowsKnownFolder.Documents));
        var invalidPath = await adapter.GetKnownFolderAsync(new KnownFolderRequest(WindowsKnownFolder.Pictures));
        var invalidEnum = await adapter.GetKnownFolderAsync(new KnownFolderRequest((WindowsKnownFolder)99));
        var nonWindows = await new WindowsShellIntegrationAdapter(
            new FakeWindowsPlatformProbe { IsWindows = false },
            folders,
            new FakeShellFolderOpener()).GetKnownFolderAsync(
                new KnownFolderRequest(WindowsKnownFolder.Desktop));

        Assert.Equal(WindowsAdapterErrorCodes.NotFound, missing.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.NotFound, invalidPath.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, invalidEnum.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterStatus.Unsupported, nonWindows.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.UnsupportedPlatform, nonWindows.Outcome.ErrorCode);
    }

    [Fact]
    public async Task OpenFolder_opens_existing_folder_inside_known_root()
    {
        var desktop = _temp.CreateDirectory("Desktop");
        var target = _temp.CreateDirectory(Path.Combine("Desktop", "Projects"));
        var opener = new FakeShellFolderOpener();
        var adapter = new WindowsShellIntegrationAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeKnownFolderResolver().Set(WindowsKnownFolder.Desktop, desktop),
            opener);

        var result = await adapter.OpenFolderAsync(new ShellOpenFolderRequest(target));

        Assert.True(result.Outcome.IsSuccess);
        Assert.True(result.Opened);
        Assert.Single(opener.OpenedPaths);
        Assert.Equal(Path.GetFullPath(target), opener.OpenedPaths[0]);
    }

    [Fact]
    public async Task OpenFolder_allows_folder_below_drive_root_known_folder()
    {
        var driveRoot = Path.GetPathRoot(_temp.Path)!;
        var target = _temp.CreateDirectory("Nested");
        var opener = new FakeShellFolderOpener();
        var adapter = new WindowsShellIntegrationAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeKnownFolderResolver().Set(WindowsKnownFolder.Desktop, driveRoot),
            opener);

        var result = await adapter.OpenFolderAsync(new ShellOpenFolderRequest(target));

        Assert.True(result.Outcome.IsSuccess);
        Assert.Equal(Path.GetFullPath(target), Assert.Single(opener.OpenedPaths));
    }

    [Fact]
    public async Task OpenFolder_rejects_paths_outside_known_locations_and_missing_paths()
    {
        var desktop = _temp.CreateDirectory("Desktop");
        var outside = _temp.CreateDirectory("Outside");
        var missing = Path.Combine(desktop, "Missing");
        var file = _temp.CreateFile(Path.Combine("Desktop", "file.txt"));
        var opener = new FakeShellFolderOpener();
        var adapter = new WindowsShellIntegrationAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeKnownFolderResolver().Set(WindowsKnownFolder.Desktop, desktop),
            opener);

        var outsideResult = await adapter.OpenFolderAsync(new ShellOpenFolderRequest(outside));
        var missingResult = await adapter.OpenFolderAsync(new ShellOpenFolderRequest(missing));
        var fileResult = await adapter.OpenFolderAsync(new ShellOpenFolderRequest(file));
        var relativeResult = await adapter.OpenFolderAsync(new ShellOpenFolderRequest("Desktop"));
        var traversal = await adapter.OpenFolderAsync(new ShellOpenFolderRequest(Path.Combine(desktop, "..", "Outside")));

        Assert.Equal(WindowsAdapterErrorCodes.PathNotAllowed, outsideResult.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.PathNotAllowed, traversal.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.NotFound, missingResult.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.NotFound, fileResult.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, relativeResult.Outcome.ErrorCode);
        Assert.Empty(opener.OpenedPaths);
    }

    [Fact]
    public async Task Cancelled_requests_return_cancelled_without_side_effects()
    {
        var desktop = _temp.CreateDirectory("Desktop");
        var opener = new FakeShellFolderOpener();
        var adapter = new WindowsShellIntegrationAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeKnownFolderResolver().Set(WindowsKnownFolder.Desktop, desktop),
            opener);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var known = await adapter.GetKnownFolderAsync(
            new KnownFolderRequest(WindowsKnownFolder.Desktop),
            cancellation.Token);
        var open = await adapter.OpenFolderAsync(
            new ShellOpenFolderRequest(desktop),
            cancellation.Token);

        Assert.Equal(WindowsAdapterStatus.Cancelled, known.Outcome.Status);
        Assert.Equal(WindowsAdapterStatus.Cancelled, open.Outcome.Status);
        Assert.Empty(opener.OpenedPaths);
    }

    [Fact]
    public async Task Shell_open_failure_is_reported_without_leaking_details()
    {
        var desktop = _temp.CreateDirectory("Desktop");
        var adapter = new WindowsShellIntegrationAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeKnownFolderResolver().Set(WindowsKnownFolder.Desktop, desktop),
            new FakeShellFolderOpener
            {
                OnOpen = _ => throw new System.ComponentModel.Win32Exception("raw shell secret")
            });

        var result = await adapter.OpenFolderAsync(new ShellOpenFolderRequest(desktop));

        Assert.Equal(WindowsAdapterStatus.Failed, result.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.ShellFailed, result.Outcome.ErrorCode);
        Assert.False(result.Opened);
        Assert.DoesNotContain("secret", result.Outcome.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Null_requests_are_rejected()
    {
        var adapter = new WindowsShellIntegrationAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeKnownFolderResolver(),
            new FakeShellFolderOpener());

        await Assert.ThrowsAsync<ArgumentNullException>(() => adapter.GetKnownFolderAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => adapter.OpenFolderAsync(null!));
    }
}
