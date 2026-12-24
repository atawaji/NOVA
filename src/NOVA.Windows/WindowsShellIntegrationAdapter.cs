using System.ComponentModel;
using System.Diagnostics;
using NOVA.Contracts.Windows;

namespace NOVA.Windows;

/// <summary>Opens one validated folder through the Windows shell.</summary>
internal interface IShellFolderOpener
{
    void Open(string folderPath);
}

internal sealed class DefaultShellFolderOpener : IShellFolderOpener
{
    public void Open(string folderPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = folderPath,
            UseShellExecute = true,
            Verb = "open"
        };

        using var process = Process.Start(startInfo);
    }
}

/// <summary>
/// Bounded shell integration adapter. It resolves known user folders and opens only
/// existing directories that remain inside an approved known user location; arbitrary
/// paths, shell verbs, command lines and arguments are not representable.
/// </summary>
public sealed class WindowsShellIntegrationAdapter : IShellIntegrationAdapter
{
    private static readonly WindowsKnownFolder[] KnownFolders =
    [
        WindowsKnownFolder.Desktop,
        WindowsKnownFolder.Documents,
        WindowsKnownFolder.Pictures,
        WindowsKnownFolder.Music,
        WindowsKnownFolder.Videos
    ];

    private readonly IWindowsPlatformProbe _probe;
    private readonly IKnownFolderResolver _folders;
    private readonly IShellFolderOpener _opener;

    /// <summary>Creates an adapter over the current process host.</summary>
    public WindowsShellIntegrationAdapter()
        : this(new DefaultWindowsPlatformProbe(), new EnvironmentKnownFolderResolver(), new DefaultShellFolderOpener())
    {
    }

    internal WindowsShellIntegrationAdapter(
        IWindowsPlatformProbe probe,
        IKnownFolderResolver folders,
        IShellFolderOpener opener)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(opener);
        _probe = probe;
        _folders = folders;
        _opener = opener;
    }

    /// <inheritdoc />
    public Task<KnownFolderResult> GetKnownFolderAsync(
        KnownFolderRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(new KnownFolderResult
            {
                Outcome = WindowsAdapterOutcome.Cancelled("The known folder request was cancelled."),
                Folder = request.Folder
            });
        }

        if (!_probe.IsWindows)
        {
            return Task.FromResult(new KnownFolderResult
            {
                Outcome = WindowsAdapterOutcome.Unsupported(
                    WindowsAdapterErrorCodes.UnsupportedPlatform,
                    "Known folders are only available on Windows."),
                Folder = request.Folder
            });
        }

        if (!Enum.IsDefined(request.Folder))
        {
            return Task.FromResult(new KnownFolderResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.InvalidRequest,
                    "The requested known folder is not supported."),
                Folder = request.Folder
            });
        }

        try
        {
            var path = _folders.GetFolderPath(request.Folder);
            var normalized = WindowsAdapterRules.NormalizeAbsolutePath(path, WindowsIntegrationContract.MaxPathLength);
            if (normalized is null || !Directory.Exists(normalized))
            {
                return Task.FromResult(new KnownFolderResult
                {
                    Outcome = WindowsAdapterOutcome.Failure(
                        WindowsAdapterErrorCodes.NotFound,
                        "The requested known folder is not available for this user."),
                    Folder = request.Folder
                });
            }

            return Task.FromResult(new KnownFolderResult
            {
                Outcome = WindowsAdapterOutcome.Success("The known folder was resolved."),
                Folder = request.Folder,
                Path = normalized
            });
        }
        catch (Exception)
        {
            return Task.FromResult(new KnownFolderResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.OsError,
                    "The known folder could not be resolved."),
                Folder = request.Folder
            });
        }
    }

    /// <inheritdoc />
    public Task<ShellFolderOpenResult> OpenFolderAsync(
        ShellOpenFolderRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(new ShellFolderOpenResult
            {
                Outcome = WindowsAdapterOutcome.Cancelled("The folder open request was cancelled.")
            });
        }

        if (!_probe.IsWindows)
        {
            return Task.FromResult(new ShellFolderOpenResult
            {
                Outcome = WindowsAdapterOutcome.Unsupported(
                    WindowsAdapterErrorCodes.UnsupportedPlatform,
                    "Shell folder integration is only available on Windows.")
            });
        }

        var normalized = WindowsAdapterRules.NormalizeAbsolutePath(
            request.FolderPath,
            WindowsIntegrationContract.MaxPathLength);
        if (normalized is null)
        {
            return Task.FromResult(new ShellFolderOpenResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.InvalidRequest,
                    "The folder path is not valid.")
            });
        }

        if (!Directory.Exists(normalized))
        {
            return Task.FromResult(new ShellFolderOpenResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.NotFound,
                    "The folder does not exist.")
            });
        }

        try
        {
            var isInsideKnownFolder = false;
            foreach (var folder in KnownFolders)
            {
                var root = WindowsAdapterRules.NormalizeAbsolutePath(
                    _folders.GetFolderPath(folder),
                    WindowsIntegrationContract.MaxPathLength);
                if (root is not null && WindowsAdapterRules.IsWithinRoot(normalized, root))
                {
                    isInsideKnownFolder = true;
                    break;
                }
            }

            if (!isInsideKnownFolder)
            {
                return Task.FromResult(new ShellFolderOpenResult
                {
                    Outcome = WindowsAdapterOutcome.Failure(
                        WindowsAdapterErrorCodes.PathNotAllowed,
                        "The folder is outside the approved user locations.")
                });
            }

            _opener.Open(normalized);
            return Task.FromResult(new ShellFolderOpenResult
            {
                Outcome = WindowsAdapterOutcome.Success("The folder open request was accepted."),
                Opened = true
            });
        }
        catch (Exception exception) when (exception is Win32Exception
            or InvalidOperationException
            or UnauthorizedAccessException)
        {
            return Task.FromResult(new ShellFolderOpenResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.ShellFailed,
                    "The folder could not be opened in the shell.")
            });
        }
        catch (Exception)
        {
            return Task.FromResult(new ShellFolderOpenResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.OsError,
                    "The folder open request failed unexpectedly.")
            });
        }
    }
}
