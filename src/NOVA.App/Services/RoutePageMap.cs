using NOVA.Contracts.Navigation;
using NOVA.Pages;

namespace NOVA.Services;

/// <summary>
/// Maps stable route identifiers to the page type hosted by the shell frame.
/// Routes without a dedicated page use the shared accessible placeholder page.
/// </summary>
public static class RoutePageMap
{
    /// <summary>Returns the page type for a route.</summary>
    /// <param name="routeId">Stable route identifier.</param>
    /// <returns>Page type to navigate to.</returns>
    public static Type GetPageType(string routeId) => routeId switch
    {
        RouteIds.Dashboard => typeof(DashboardPage),
        RouteIds.Assistant => typeof(AssistantPage),
        RouteIds.Console => typeof(ConsolePage),
        RouteIds.Capabilities => typeof(CapabilitiesPage),
        RouteIds.Activity => typeof(ActivityPage),
        RouteIds.Settings => typeof(SettingsPage),
        RouteIds.Experimental => typeof(ExperimentalPage),
        _ => typeof(PlaceholderPage)
    };
}
