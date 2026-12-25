using NOVA.Contracts.Navigation;

namespace NOVA.Core.Navigation;

/// <summary>
/// Immutable registry of the shell routes declared in the product specification.
/// Route metadata lives in one place so the shell, navigation service and tests
/// cannot drift apart.
/// </summary>
public static class RouteRegistry
{
    private static readonly IReadOnlyList<RouteDefinition> RegisteredRoutes =
    [
        new(
            RouteIds.Dashboard,
            "Dashboard",
            "Overview of NOVA status, recent activity and quick links.",
            "Overview",
            "\uE80F"),
        new(
            RouteIds.Assistant,
            "Assistant",
            "Conversational control surface for understanding and planning requests.",
            "Assist",
            "\uE8BD"),
        new(
            RouteIds.Console,
            "Console",
            "Inspect interpreted requests and execution plans before approval.",
            "Assist",
            "\uE756"),
        new(
            RouteIds.Automation,
            "Automation",
            "Reviewed workflows and repeatable routines.",
            "Operate",
            "\uE8B4"),
        new(
            RouteIds.System,
            "System",
            "Read-only system information and health summaries.",
            "Operate",
            "\uE950"),
        new(
            RouteIds.Files,
            "Files",
            "User-authorized file discovery and organization.",
            "Operate",
            "\uE8B7"),
        new(
            RouteIds.Applications,
            "Applications",
            "Approved application discovery and launch controls.",
            "Operate",
            "\uE71D"),
        new(
            RouteIds.Capabilities,
            "Capabilities",
            "Registered capabilities, permissions and policy status.",
            "Review",
            "\uE8F1"),
        new(
            RouteIds.Plugins,
            "Plugins",
            "Optional extensions and their declared permissions.",
            "Review",
            "\uEA86"),
        new(
            RouteIds.Activity,
            "Activity",
            "Privacy-minimized history of actions, outcomes and diagnostic export.",
            "Review",
            "\uE81C"),
        new(
            RouteIds.Settings,
            "Settings",
            "Application, appearance, language, privacy and diagnostic preferences.",
            "Configure",
            "\uE713"),
        new(
            RouteIds.Help,
            "Help",
            "Guidance, safety explanations and supported workflows.",
            "Configure",
            "\uE897"),
        new(
            RouteIds.Experimental,
            "Experimental",
            "Experimental UI style previews. Not a replacement for the production shell.",
            "Experiment",
            "\uE945")
    ];

    private static readonly IReadOnlyDictionary<string, RouteDefinition> ById =
        RegisteredRoutes.ToDictionary(route => route.Id, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyList<string> RegisteredGroups =
        RegisteredRoutes
            .Select(route => route.Group)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    /// <summary>All registered routes in navigation order.</summary>
    public static IReadOnlyList<RouteDefinition> Routes => RegisteredRoutes;

    /// <summary>Distinct navigation group names in display order.</summary>
    public static IReadOnlyList<string> Groups => RegisteredGroups;

    /// <summary>Finds a route by its stable identifier.</summary>
    /// <param name="routeId">Route identifier to look up.</param>
    /// <returns>The matching route, or <see langword="null"/> when unknown.</returns>
    public static RouteDefinition? Find(string? routeId)
    {
        if (string.IsNullOrWhiteSpace(routeId))
        {
            return null;
        }

        return ById.TryGetValue(routeId.Trim(), out var route) ? route : null;
    }

    /// <summary>Determines whether a route identifier is registered.</summary>
    /// <param name="routeId">Route identifier to test.</param>
    /// <returns>True when the route exists.</returns>
    public static bool Contains(string? routeId) => Find(routeId) is not null;

    /// <summary>Returns all routes belonging to one navigation group.</summary>
    /// <param name="group">Group name.</param>
    /// <returns>Routes in display order.</returns>
    public static IReadOnlyList<RouteDefinition> GetRoutesInGroup(string group) =>
        RegisteredRoutes
            .Where(route => string.Equals(route.Group, group, StringComparison.Ordinal))
            .ToArray();
}
