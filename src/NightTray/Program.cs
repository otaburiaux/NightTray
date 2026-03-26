using System;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using NightTray.Services;

namespace NightTray;

public static class Program
{
    private static NightLightService? _nightLight;
    private static SettingsService? _settings;
    private static TrayIconManager? _trayManager;

    [STAThread]
    public static void Main(string[] args)
    {
        // Required for single-file publish: tell Windows App SDK where the runtime files are
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);

        // Ensure single instance
        using var mutex = new Mutex(true, "NightTray_SingleInstance", out bool createdNew);
        if (!createdNew) return;

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);

            var app = new App();

            _nightLight = new NightLightService();
            _settings = new SettingsService();

            _trayManager = new TrayIconManager(_nightLight, _settings, DispatcherQueue.GetForCurrentThread());
            _trayManager.Show();

            _nightLight.StartWatching();
        });

        _trayManager?.Dispose();
        _nightLight?.Dispose();
    }
}
