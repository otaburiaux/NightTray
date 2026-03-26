using Microsoft.UI.Xaml;

namespace NightTray;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // No main window — tray-only app.
        // TrayIcon is set up in Program.cs.
    }
}
