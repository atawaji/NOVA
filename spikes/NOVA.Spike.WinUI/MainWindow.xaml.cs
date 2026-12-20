using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace NovaSpikeWinUI;

/// <summary>Main window of the Spike B build validation app.</summary>
public sealed partial class MainWindow : Window
{
    private int _probeCount;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var marker = Environment.GetEnvironmentVariable("NOVA_SPIKE_MARKER");
        if (!string.IsNullOrWhiteSpace(marker))
        {
            File.WriteAllText(marker, "window-loaded");
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("NOVA_SPIKE_AUTOCLOSE_MS"), out var delay) && delay > 0)
        {
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(delay);
            timer.IsRepeating = false;
            timer.Tick += (_, _) => Close();
            timer.Start();
        }
    }

    private void OnProbeClick(object sender, RoutedEventArgs e)
    {
        _probeCount++;
        StatusText.Text = $"Probe clicked {_probeCount} time(s). XAML and code-behind are working.";
    }
}

