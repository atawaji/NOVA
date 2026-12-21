using NOVA.Contracts.Navigation;

namespace NOVA.Core.Navigation;

/// <summary>
/// Control-plane navigation contract used by the shell and view models.
/// Pages never navigate by constructing frames or routes directly.
/// </summary>
public interface INavigationService
{
    /// <summary>Route that is currently active, if navigation has occurred.</summary>
    RouteDefinition? CurrentRoute { get; }

    /// <summary>True when a previous route is available.</summary>
    bool CanGoBack { get; }

    /// <summary>Raised after the current route changes.</summary>
    event EventHandler<NavigationChangedEventArgs>? NavigationChanged;

    /// <summary>Opens a registered, enabled route.</summary>
    /// <param name="routeId">Stable route identifier.</param>
    /// <returns>The navigation outcome.</returns>
    NavigationResult Navigate(string routeId);

    /// <summary>Returns to the previous route when one exists.</summary>
    /// <returns>The navigation outcome.</returns>
    NavigationResult GoBack();
}
