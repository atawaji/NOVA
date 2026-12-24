using NOVA.Contracts.Windows;

namespace NOVA.Windows;

/// <summary>Resolves safe application identifiers to an approved executable target.</summary>
public sealed class WindowsApplicationCatalog : IApplicationResolver
{
    private static readonly IReadOnlyDictionary<string, (string Id, string Directory, string FileName)> ApprovedApplications =
        new Dictionary<string, (string, string, string)>(StringComparer.Ordinal)
        {
            ["notepad"] = ("notepad", "system", "notepad.exe"),
            ["calculator"] = ("calculator", "system", "calc.exe"),
            ["calc"] = ("calculator", "system", "calc.exe"),
            ["paint"] = ("paint", "system", "mspaint.exe"),
            ["mspaint"] = ("paint", "system", "mspaint.exe"),
            ["explorer"] = ("explorer", "windows", "explorer.exe"),
            ["file explorer"] = ("explorer", "windows", "explorer.exe")
        };

    private readonly string _systemDirectory;
    private readonly string _windowsDirectory;

    /// <summary>Creates a catalog over the current Windows installation.</summary>
    public WindowsApplicationCatalog()
        : this(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows))
    {
    }

    internal WindowsApplicationCatalog(string systemDirectory, string windowsDirectory)
    {
        _systemDirectory = systemDirectory ?? string.Empty;
        _windowsDirectory = windowsDirectory ?? string.Empty;
    }

    /// <inheritdoc />
    public ApplicationResolutionResult Resolve(string? application)
    {
        var normalized = WindowsAdapterRules.NormalizeIdentifier(application);
        if (normalized is null)
        {
            return new ApplicationResolutionResult(
                IsResolved: false,
                null,
                null,
                WindowsAdapterErrorCodes.InvalidRequest,
                "The application identifier is not valid.");
        }

        var key = string.Join(
            " ",
            normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToLowerInvariant();
        if (!ApprovedApplications.TryGetValue(key, out var entry))
        {
            return new ApplicationResolutionResult(
                IsResolved: false,
                null,
                null,
                WindowsAdapterErrorCodes.NotFound,
                "The requested application is not in the approved application catalog.");
        }

        var root = string.Equals(entry.Directory, "system", StringComparison.Ordinal)
            ? _systemDirectory
            : _windowsDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
        {
            return new ApplicationResolutionResult(
                IsResolved: false,
                null,
                null,
                WindowsAdapterErrorCodes.NotFound,
                "The approved application location is not available on this host.");
        }

        try
        {
            var executablePath = Path.GetFullPath(Path.Combine(root, entry.FileName));
            if (!File.Exists(executablePath))
            {
                return new ApplicationResolutionResult(
                    IsResolved: false,
                    null,
                    null,
                    WindowsAdapterErrorCodes.NotFound,
                    "The approved application is not installed on this host.");
            }

            return new ApplicationResolutionResult(
                IsResolved: true,
                entry.Id,
                executablePath,
                null,
                "The application identifier resolved to an approved executable.");
        }
        catch (Exception exception) when (exception is ArgumentException
            or NotSupportedException
            or PathTooLongException
            or System.Security.SecurityException)
        {
            return new ApplicationResolutionResult(
                IsResolved: false,
                null,
                null,
                WindowsAdapterErrorCodes.NotFound,
                "The approved application location is not valid on this host.");
        }
    }
}
