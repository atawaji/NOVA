using NOVA.Contracts.Navigation;

namespace NOVA.Core.Navigation;

/// <summary>
/// Thread-safe in-memory navigation service with a bounded back stack.
/// It validates every requested route against <see cref="RouteRegistry"/>.
/// </summary>
public sealed class NavigationService : INavigationService
{
    private const int MaxHistoryDepth = 50;

    private readonly object _gate = new();
    private readonly List<RouteDefinition> _history = [];

    /// <inheritdoc />
    public RouteDefinition? CurrentRoute
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    private RouteDefinition? _current;

    /// <inheritdoc />
    public bool CanGoBack
    {
        get
        {
            lock (_gate)
            {
                return _history.Count > 0;
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler<NavigationChangedEventArgs>? NavigationChanged;

    /// <inheritdoc />
    public NavigationResult Navigate(string routeId)
    {
        if (string.IsNullOrWhiteSpace(routeId))
        {
            return NavigationResult.Fail(routeId ?? string.Empty, "route.empty", "A route identifier is required.");
        }

        var route = RouteRegistry.Find(routeId);
        if (route is null)
        {
            return NavigationResult.Fail(routeId, "route.unknown", $"The route '{routeId}' is not registered.");
        }

        if (!route.IsEnabled)
        {
            return NavigationResult.Fail(routeId, "route.disabled", $"The route '{route.Id}' is not enabled in this build.");
        }

        var changed = false;
        lock (_gate)
        {
            if (_current is null || !string.Equals(_current.Id, route.Id, StringComparison.Ordinal))
            {
                if (_current is not null)
                {
                    _history.Add(_current);
                    if (_history.Count > MaxHistoryDepth)
                    {
                        _history.RemoveAt(0);
                    }
                }

                _current = route;
                changed = true;
            }
        }

        if (changed)
        {
            NavigationChanged?.Invoke(this, new NavigationChangedEventArgs(route));
        }

        return NavigationResult.Ok(route.Id);
    }

    /// <inheritdoc />
    public NavigationResult GoBack()
    {
        RouteDefinition? previous;
        lock (_gate)
        {
            if (_history.Count == 0)
            {
                return NavigationResult.Fail(string.Empty, "history.empty", "There is no previous route to return to.");
            }

            var index = _history.Count - 1;
            previous = _history[index];
            _history.RemoveAt(index);
            _current = previous;
        }

        NavigationChanged?.Invoke(this, new NavigationChangedEventArgs(previous));
        return NavigationResult.Ok(previous.Id);
    }
}
