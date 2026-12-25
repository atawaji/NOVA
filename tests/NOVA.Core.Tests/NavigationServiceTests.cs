using NOVA.Contracts.Navigation;
using NOVA.Core.Navigation;
using Xunit;

namespace NOVA.Core.Tests;

public sealed class NavigationServiceTests
{
    [Fact]
    public void RegistryContainsEveryRequiredRouteInDisplayOrder()
    {
        Assert.Equal(RouteIds.All, RouteRegistry.Routes.Select(route => route.Id).ToArray());
        Assert.Equal(13, RouteRegistry.Routes.Count);
        Assert.Equal(RouteRegistry.Routes.Count, RouteRegistry.Routes.Select(route => route.Id).Distinct(StringComparer.Ordinal).Count());

        foreach (var route in RouteRegistry.Routes)
        {
            Assert.True(route.IsEnabled);
            Assert.False(string.IsNullOrWhiteSpace(route.Title));
            Assert.False(string.IsNullOrWhiteSpace(route.Description));
            Assert.False(string.IsNullOrWhiteSpace(route.Group));
            Assert.False(string.IsNullOrWhiteSpace(route.IconGlyph));
            Assert.Contains(route.Group, RouteRegistry.Groups);
            Assert.Contains(route, RouteRegistry.GetRoutesInGroup(route.Group));
        }
    }

    [Fact]
    public void EveryRouteOpensAndRaisesChangeEvent()
    {
        var navigation = new NavigationService();
        var changes = new List<string>();
        navigation.NavigationChanged += (_, args) => changes.Add(args.Route.Id);

        foreach (var routeId in RouteIds.All)
        {
            var result = navigation.Navigate(routeId);

            Assert.True(result.Success);
            Assert.Null(result.ErrorCode);
            Assert.Equal(routeId, navigation.CurrentRoute?.Id);
        }

        Assert.Equal(RouteIds.All, changes);
        Assert.True(navigation.CanGoBack);
    }

    [Fact]
    public void UnknownAndEmptyRoutesFailWithoutChangingCurrentRoute()
    {
        var navigation = new NavigationService();
        Assert.True(navigation.Navigate(RouteIds.Dashboard).Success);

        var unknown = navigation.Navigate("does-not-exist");
        var empty = navigation.Navigate("  ");

        Assert.False(unknown.Success);
        Assert.Equal("route.unknown", unknown.ErrorCode);
        Assert.False(empty.Success);
        Assert.Equal("route.empty", empty.ErrorCode);
        Assert.Equal(RouteIds.Dashboard, navigation.CurrentRoute?.Id);
        Assert.False(navigation.CanGoBack);
    }

    [Fact]
    public void SameRouteDoesNotDuplicateHistoryOrRaiseEvent()
    {
        var navigation = new NavigationService();
        var count = 0;
        navigation.NavigationChanged += (_, _) => count++;

        navigation.Navigate(RouteIds.Dashboard);
        navigation.Navigate(RouteIds.Dashboard);

        Assert.Equal(1, count);
        Assert.False(navigation.CanGoBack);
    }

    [Fact]
    public void BackReturnsThroughHistoryAndFailsWhenEmpty()
    {
        var navigation = new NavigationService();
        navigation.Navigate(RouteIds.Dashboard);
        navigation.Navigate(RouteIds.Activity);
        navigation.Navigate(RouteIds.Settings);

        var back = navigation.GoBack();
        Assert.True(back.Success);
        Assert.Equal(RouteIds.Activity, navigation.CurrentRoute?.Id);

        Assert.True(navigation.GoBack().Success);
        Assert.Equal(RouteIds.Dashboard, navigation.CurrentRoute?.Id);
        Assert.False(navigation.CanGoBack);

        var exhausted = navigation.GoBack();
        Assert.False(exhausted.Success);
        Assert.Equal("history.empty", exhausted.ErrorCode);
        Assert.Equal(RouteIds.Dashboard, navigation.CurrentRoute?.Id);
    }

    [Fact]
    public void HistoryIsBounded()
    {
        var navigation = new NavigationService();
        navigation.Navigate(RouteIds.Dashboard);
        for (var i = 0; i < 80; i++)
        {
            var next = RouteIds.All[(i % (RouteIds.All.Count - 1)) + 1];
            navigation.Navigate(next);
        }

        var steps = 0;
        while (navigation.CanGoBack)
        {
            Assert.True(navigation.GoBack().Success);
            steps++;
        }

        Assert.Equal(50, steps);
    }
}
