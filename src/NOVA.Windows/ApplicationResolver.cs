namespace NOVA.Windows;

/// <summary>Outcome of resolving a safe application identifier to an executable target.</summary>
/// <param name="IsResolved">True only when an approved executable is available.</param>
/// <param name="ApplicationId">Normalized approved application identifier when resolved.</param>
/// <param name="ExecutablePath">Absolute existing executable path when resolved.</param>
/// <param name="ErrorCode">Stable error code when not resolved.</param>
/// <param name="Message">Short safe explanation.</param>
public sealed record ApplicationResolutionResult(
    bool IsResolved,
    string? ApplicationId,
    string? ExecutablePath,
    string? ErrorCode,
    string Message);

/// <summary>
/// Resolves a safe application name or identifier to an approved executable target.
/// Implementations must not accept command lines, arguments or script fragments.
/// </summary>
public interface IApplicationResolver
{
    /// <summary>Resolves one application identifier.</summary>
    /// <param name="application">Application name or identifier.</param>
    /// <returns>The bounded resolution outcome.</returns>
    ApplicationResolutionResult Resolve(string? application);
}
