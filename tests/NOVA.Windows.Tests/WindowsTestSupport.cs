using NOVA.Contracts.Activity;
using NOVA.Contracts.Authorization;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Windows;

namespace NOVA.Windows.Tests;

internal sealed class FakeWindowsPlatformProbe : IWindowsPlatformProbe
{
    public bool IsWindows { get; set; } = true;

    public Version OsVersion { get; set; } = new(10, 0, 26300);

    public CapabilityArchitecture Architecture { get; set; } = CapabilityArchitecture.X64;

    public bool IsNotificationApiAvailable { get; set; } = true;
}

internal sealed class FakeApplicationProcessLauncher : IApplicationProcessLauncher
{
    public List<string> StartedPaths { get; } = [];

    public Func<string, bool>? OnStart { get; set; }

    public bool Start(string executablePath)
    {
        StartedPaths.Add(executablePath);
        return OnStart?.Invoke(executablePath) ?? true;
    }
}

internal sealed class FakeKnownFolderResolver : IKnownFolderResolver
{
    private readonly Dictionary<WindowsKnownFolder, string?> _folders = [];

    public FakeKnownFolderResolver Set(WindowsKnownFolder folder, string? path)
    {
        _folders[folder] = path;
        return this;
    }

    public string? GetFolderPath(WindowsKnownFolder folder) =>
        _folders.TryGetValue(folder, out var path) ? path : null;
}

internal sealed class FakeShellFolderOpener : IShellFolderOpener
{
    public List<string> OpenedPaths { get; } = [];

    public Action<string>? OnOpen { get; set; }

    public void Open(string folderPath)
    {
        OpenedPaths.Add(folderPath);
        OnOpen?.Invoke(folderPath);
    }
}

internal sealed class FakeToastPresenter : IWindowsToastPresenter
{
    public List<(string Title, string Body)> Presented { get; } = [];

    public Action<string, string>? OnShow { get; set; }

    public void Show(string title, string body)
    {
        Presented.Add((title, body));
        OnShow?.Invoke(title, body);
    }
}

internal sealed class FakeSystemInfoAdapter : ISystemInfoAdapter
{
    private readonly Func<SystemInfoRequest, CancellationToken, Task<SystemInfoResult>> _read;

    public FakeSystemInfoAdapter(
        Func<SystemInfoRequest, CancellationToken, Task<SystemInfoResult>> read)
    {
        _read = read;
    }

    public int Calls { get; private set; }

    public List<SystemInfoRequest> Requests { get; } = [];

    public Task<SystemInfoResult> ReadAsync(
        SystemInfoRequest request,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        Requests.Add(request);
        return _read(request, cancellationToken);
    }

    public static FakeSystemInfoAdapter Success(
        string osVersion = "10.0.26300",
        string platform = "Windows",
        string? architecture = "x64") =>
        new((request, _) => Task.FromResult(new SystemInfoResult
        {
            Outcome = WindowsAdapterOutcome.Success("System information read."),
            OsVersion = osVersion,
            Platform = platform,
            Architecture = request.IncludeArchitecture ? architecture : null
        }));
}

internal sealed class FakeApplicationLifecycleAdapter : IApplicationLifecycleAdapter
{
    private readonly Func<ApplicationLaunchRequest, CancellationToken, Task<ApplicationLaunchResult>> _launch;

    public FakeApplicationLifecycleAdapter(
        Func<ApplicationLaunchRequest, CancellationToken, Task<ApplicationLaunchResult>> launch)
    {
        _launch = launch;
    }

    public int Calls { get; private set; }

    public List<ApplicationLaunchRequest> Requests { get; } = [];

    public Task<ApplicationLaunchResult> LaunchAsync(
        ApplicationLaunchRequest request,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        Requests.Add(request);
        return _launch(request, cancellationToken);
    }

    public static FakeApplicationLifecycleAdapter Success() =>
        new((request, _) => Task.FromResult(new ApplicationLaunchResult
        {
            Outcome = WindowsAdapterOutcome.Success("Application launch accepted."),
            Launched = true,
            ApplicationId = request.ApplicationId
        }));
}

internal sealed class FakeApplicationResolver : IApplicationResolver
{
    private readonly Func<string?, ApplicationResolutionResult> _resolve;

    public FakeApplicationResolver(Func<string?, ApplicationResolutionResult> resolve)
    {
        _resolve = resolve;
    }

    public static FakeApplicationResolver Fixed(
        string applicationId = "notepad",
        string executablePath = @"C:\Windows\System32\notepad.exe") =>
        new(_ => new ApplicationResolutionResult(
            true,
            applicationId,
            executablePath,
            null,
            "resolved"));

    public List<string?> Requests { get; } = [];

    public ApplicationResolutionResult Resolve(string? application)
    {
        Requests.Add(application);
        return _resolve(application);
    }
}

internal sealed class InMemoryPermissionStore : IPermissionStore
{
    private readonly List<PermissionGrantRecord> _grants = [];

    public Task<PermissionSnapshot> LoadAsync(
        string principalId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var grants = _grants
            .Where(grant => string.Equals(grant.PrincipalId, principalId, StringComparison.Ordinal))
            .OrderBy(grant => grant.Permission, StringComparer.Ordinal)
            .ToArray();
        return Task.FromResult(new PermissionSnapshot(
            AuthorizationContract.CurrentSchemaVersion,
            principalId,
            grants,
            LoadSucceeded: true,
            "Permission grants loaded."));
    }

    public Task<PermissionMutationResult> GrantAsync(
        PermissionGrantRecord grant,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _grants.Add(grant);
        return Task.FromResult(PermissionMutationResult.Success(
            "permission_granted",
            "Permission granted.",
            grant));
    }

    public Task<PermissionMutationResult> RevokeAsync(
        string principalId,
        string permission,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var removed = _grants.RemoveAll(grant =>
            string.Equals(grant.PrincipalId, principalId, StringComparison.Ordinal)
            && string.Equals(grant.Permission, permission, StringComparison.Ordinal)) > 0;
        return Task.FromResult(removed
            ? PermissionMutationResult.Success("permission_revoked", "Permission revoked.")
            : PermissionMutationResult.Failure("permission_not_found", "Permission was not granted."));
    }
}

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "NOVA.Windows.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string CreateFile(string relativePath)
    {
        var fullPath = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath)!);
        File.WriteAllBytes(fullPath, []);
        return fullPath;
    }

    public string CreateDirectory(string relativePath)
    {
        var fullPath = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(fullPath);
        return fullPath;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (Exception)
        {
            // Best-effort test cleanup.
        }
    }
}
