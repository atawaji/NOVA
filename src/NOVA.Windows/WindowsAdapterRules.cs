using NOVA.Contracts.Windows;

namespace NOVA.Windows;

/// <summary>Shared version and input validation rules for the Windows adapters.</summary>
internal static class WindowsAdapterRules
{
    /// <summary>Returns true when the version meets the declared Windows compatibility floor.</summary>
    /// <param name="version">Detected operating system version.</param>
    /// <returns>True when the version is Windows 10 build 17763 or newer.</returns>
    public static bool MeetsMinimumVersion(Version? version)
    {
        if (version is null)
        {
            return false;
        }

        const int minimumBuild = WindowsIntegrationContract.MinimumSupportedBuild;
        return version.Major > 10
            || (version.Major == 10
                && (version.Minor > 0 || (version.Minor == 0 && version.Build >= minimumBuild)));
    }

    /// <summary>
    /// Validates a bounded single-line text value. Control characters are rejected so
    /// text cannot smuggle formatting or line-based protocol content.
    /// </summary>
    /// <param name="value">Candidate text.</param>
    /// <param name="minimumLength">Minimum trimmed length.</param>
    /// <param name="maximumLength">Maximum trimmed length.</param>
    /// <returns>The trimmed text, or null when invalid.</returns>
    public static string? NormalizeText(string? value, int minimumLength, int maximumLength)
    {
        if (value is null)
        {
            return null;
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return null;
            }
        }

        var trimmed = value.Trim();
        if (trimmed.Length < minimumLength || trimmed.Length > maximumLength)
        {
            return null;
        }

        return trimmed;
    }

    /// <summary>Validates an application-style identifier.</summary>
    /// <param name="value">Candidate identifier.</param>
    /// <returns>The normalized trimmed identifier, or null when invalid.</returns>
    public static string? NormalizeIdentifier(string? value)
    {
        var normalized = NormalizeText(value, 1, WindowsIntegrationContract.MaxIdentifierLength);
        if (normalized is null)
        {
            return null;
        }

        foreach (var character in normalized)
        {
            if (!char.IsLetterOrDigit(character) && character is not ' ' and not '.' and not '-' and not '_')
            {
                return null;
            }
        }

        if (normalized.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        return normalized;
    }

    /// <summary>
    /// Validates a bounded absolute path and rejects characters that have special
    /// meaning to shells, wildcard expansion or Windows path syntax.
    /// </summary>
    /// <param name="value">Candidate path.</param>
    /// <param name="maximumLength">Maximum accepted length.</param>
    /// <returns>The normalized full path, or null when invalid.</returns>
    public static string? NormalizeAbsolutePath(string? value, int maximumLength)
    {
        var trimmed = NormalizeText(value, 1, maximumLength);
        if (trimmed is null)
        {
            return null;
        }

        foreach (var character in trimmed)
        {
            if (character is '"' or '*' or '?' or '<' or '>' or '|')
            {
                return null;
            }
        }

        try
        {
            if (!Path.IsPathFullyQualified(trimmed))
            {
                return null;
            }

            var fullPath = Path.GetFullPath(trimmed);
            return fullPath.Length <= maximumLength ? fullPath : null;
        }
        catch (Exception exception) when (exception is ArgumentException
            or NotSupportedException
            or PathTooLongException
            or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>Returns true when <paramref name="candidate"/> equals or is inside <paramref name="root"/>.</summary>
    /// <param name="candidate">Normalized full candidate path.</param>
    /// <param name="root">Normalized full root path.</param>
    /// <returns>True when the candidate is equal to or below the root.</returns>
    public static bool IsWithinRoot(string candidate, string root)
    {
        var normalizedRoot = root.Length > 3 && root.EndsWith(Path.DirectorySeparatorChar)
            ? root.TrimEnd(Path.DirectorySeparatorChar)
            : root;
        if (string.Equals(candidate, normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalizedRoot.EndsWith(Path.DirectorySeparatorChar))
        {
            // A drive or filesystem root already ends with its separator.
            return candidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }

        return candidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            && candidate.Length > normalizedRoot.Length
            && candidate[normalizedRoot.Length] == Path.DirectorySeparatorChar;
    }
}
