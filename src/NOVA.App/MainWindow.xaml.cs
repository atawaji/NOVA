using Microsoft.UI.Xaml;

namespace NOVA;

/// <summary>
/// The application window. This hosts a Frame that displays pages.
/// </summary>
public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        RootFrame.Navigate(typeof(Pages.ShellPage));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Local launch smoke-test hooks (same convention as Spike B).
        var marker = Environment.GetEnvironmentVariable("NOVA_APP_MARKER");
        if (!string.IsNullOrWhiteSpace(marker))
        {
            File.WriteAllText(marker, "window-loaded");
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("NOVA_APP_AUTOCLOSE_MS"), out var delay) && delay > 0)
        {
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(delay);
            timer.IsRepeating = false;
            timer.Tick += (_, _) => Close();
            timer.Start();
        }
    }
}
