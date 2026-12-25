using Microsoft.UI.Xaml;
using NOVA.Contracts.Settings;

namespace NOVA.Services;

/// <summary>
/// Applies whole-application interface styles by merging a fresh token dictionary at
/// the application level, then rebuilding the shell so every page re-resolves the
/// canonical shared tokens (NovaCardStyle, NovaShellBackgroundBrush and the text
/// styles) against the active style. Buttons and platform controls keep their Fluent
/// defaults with the contrast theme selected for the active style.
/// </summary>
public static class ThemeManager
{
    private static readonly (string Key, string Suffix)[] Tokens =
    [
        ("NovaShellBackgroundBrush", "Shell"),
        ("NovaCardStyle", "CardStyle"),
        ("NovaPageTitleStyle", "PageTitleStyle"),
        ("NovaSectionTitleStyle", "SectionTitleStyle"),
        ("NovaSecondaryTextStyle", "SecondaryTextStyle")
    ];

    private static ResourceDictionary? _activeTokenDictionary;
    private static InterfaceStyle _current = InterfaceStyle.Fluent;

    /// <summary>Interface style currently applied.</summary>
    public static InterfaceStyle Current => _current;

    /// <summary>
    /// Raised after a style is applied so the hosting window can rebuild the shell.
    /// Not raised during startup, before the window exists, or when the requested
    /// style is already active.
    /// </summary>
    public static event Action<InterfaceStyle>? ShellRebuildRequested;

    /// <summary>Applies an interface style to the whole application.</summary>
    /// <param name="style">Style to activate; Fluent restores the production baseline.</param>
    /// <returns>
    /// <see langword="true"/> when a different style became active and a shell rebuild
    /// was requested; <see langword="false"/> when the style was already active.
    /// </returns>
    /// <remarks>Must be called on the UI thread.</remarks>
    public static bool Apply(InterfaceStyle style)
    {
        if (!Enum.IsDefined(style))
        {
            style = InterfaceStyle.Fluent;
        }

        if (_activeTokenDictionary is not null && style == _current)
        {
            return false;
        }

        var appResources = Application.Current.Resources;
        var tokenDictionary = new ResourceDictionary();
        foreach (var (key, suffix) in Tokens)
        {
            var tokenKey = $"NovaToken{style}_{suffix}";
            if (!appResources.TryGetValue(tokenKey, out var value) || value is null)
            {
                throw new InvalidOperationException(
                    $"The interface style resource '{tokenKey}' is not defined in application resources.");
            }

            tokenDictionary[key] = value;
        }

        // Merge the fresh dictionary before removing the previous one so every
        // canonical key stays resolvable throughout the swap. Replacing entries inside
        // a single application dictionary triggers a WinUI ResourceDictionary failure
        // after the first change, so each application owns its own dictionary object.
        appResources.MergedDictionaries.Add(tokenDictionary);
        if (_activeTokenDictionary is not null)
        {
            appResources.MergedDictionaries.Remove(_activeTokenDictionary);
        }

        _activeTokenDictionary = tokenDictionary;
        _current = style;
        ShellRebuildRequested?.Invoke(style);
        return true;
    }

    /// <summary>
    /// Resolves the contrast theme used for platform controls and shell text while an
    /// interface style is active. Fluent follows the saved application theme; the
    /// experimental styles carry fixed palettes, so they force the light palette for
    /// light surfaces and the dark palette for the dark Cyber surface to keep platform
    /// text and controls readable.
    /// </summary>
    /// <param name="style">Active interface style.</param>
    /// <param name="theme">Saved application theme preference.</param>
    /// <returns>The element theme the shell and its pages should request.</returns>
    public static ElementTheme ResolveElementTheme(InterfaceStyle style, AppTheme theme) => style switch
    {
        InterfaceStyle.Cyber => ElementTheme.Dark,
        InterfaceStyle.Neumorphism or InterfaceStyle.Glassmorphism or InterfaceStyle.MinimalModern => ElementTheme.Light,
        _ => theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        }
    };
}
