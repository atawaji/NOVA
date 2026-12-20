using Microsoft.UI.Xaml;

namespace NovaSpikeWinUI;

/// <summary>Minimal WinUI 3 application used to validate the Phase 0 build workflow.</summary>
public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
