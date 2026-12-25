namespace NOVA.Contracts.Navigation;

/// <summary>Stable identifiers for the desktop shell routes.</summary>
public static class RouteIds
{
    /// <summary>Dashboard route.</summary>
    public const string Dashboard = "dashboard";

    /// <summary>Assistant route.</summary>
    public const string Assistant = "assistant";

    /// <summary>Console route.</summary>
    public const string Console = "console";

    /// <summary>Automation route.</summary>
    public const string Automation = "automation";

    /// <summary>System route.</summary>
    public const string System = "system";

    /// <summary>Files route.</summary>
    public const string Files = "files";

    /// <summary>Applications route.</summary>
    public const string Applications = "applications";

    /// <summary>Capabilities route.</summary>
    public const string Capabilities = "capabilities";

    /// <summary>Plugins route.</summary>
    public const string Plugins = "plugins";

    /// <summary>Activity route.</summary>
    public const string Activity = "activity";

    /// <summary>Settings route.</summary>
    public const string Settings = "settings";

    /// <summary>Help route.</summary>
    public const string Help = "help";

    /// <summary>Experimental UI route (style preview surface, not a production route).</summary>
    public const string Experimental = "experimental";

    /// <summary>All required shell route identifiers.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Dashboard,
        Assistant,
        Console,
        Automation,
        System,
        Files,
        Applications,
        Capabilities,
        Plugins,
        Activity,
        Settings,
        Help,
        Experimental
    ];
}

/// <summary>
/// Declarative metadata for one shell route. The route registry owns this data;
/// pages and view models must not invent routes or bypass the navigation service.
/// </summary>
/// <param name="Id">Stable route identifier from <see cref="RouteIds"/>.</param>
/// <param name="Title">Short user-facing title.</param>
/// <param name="Description">One-line description shown in empty states.</param>
/// <param name="Group">Navigation group name.</param>
/// <param name="IconGlyph">Segoe Fluent/MDL2 glyph used by the shell.</param>
/// <param name="IsEnabled">Whether the route may be opened in this build.</param>
public sealed record RouteDefinition(
    string Id,
    string Title,
    string Description,
    string Group,
    string IconGlyph,
    bool IsEnabled = true);

/// <summary>Result of asking the navigation service to open a route.</summary>
/// <param name="Success">True when the route exists, is enabled and became current.</param>
/// <param name="RouteId">Requested route identifier.</param>
/// <param name="ErrorCode">Stable error code when <paramref name="Success"/> is false.</param>
/// <param name="Message">Human-readable explanation when <paramref name="Success"/> is false.</param>
public sealed record NavigationResult(
    bool Success,
    string RouteId,
    string? ErrorCode,
    string? Message)
{
    /// <summary>Creates a successful navigation result.</summary>
    /// <param name="routeId">Route that became current.</param>
    /// <returns>A successful result.</returns>
    public static NavigationResult Ok(string routeId) => new(true, routeId, null, null);

    /// <summary>Creates a failed navigation result.</summary>
    /// <param name="routeId">Requested route.</param>
    /// <param name="errorCode">Stable error code.</param>
    /// <param name="message">Human-readable explanation.</param>
    /// <returns>A failed result.</returns>
    public static NavigationResult Fail(string routeId, string errorCode, string message) =>
        new(false, routeId, errorCode, message);
}

/// <summary>Raised after the current shell route changes.</summary>
/// <param name="route">Route that became current.</param>
public sealed class NavigationChangedEventArgs(RouteDefinition route) : EventArgs
{
    /// <summary>Route that became current.</summary>
    public RouteDefinition Route { get; } = route;
}
