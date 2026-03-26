using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Input;
using H.NotifyIcon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NightTray.Services;

namespace NightTray;

public sealed class TrayIconManager : IDisposable
{
    private readonly TaskbarIcon _trayIcon;
    private readonly NightLightService _nightLight;
    private readonly SettingsService _settings;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings;
    private PopupWindow? _popup;

    public TrayIconManager(NightLightService nightLight, SettingsService settings, DispatcherQueue dispatcherQueue)
    {
        _nightLight = nightLight;
        _settings = settings;
        _dispatcherQueue = dispatcherQueue;

        _trayIcon = new TaskbarIcon
        {
            ToolTipText = "NightTray",
            NoLeftClickDelay = true,
            ContextMenuMode = ContextMenuMode.SecondWindow,
            ContextFlyout = BuildContextMenu(),
            LeftClickCommand = new RelayCommand(() =>
            {
                if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0)
                {
                    _nightLight.SetEnabled(!_nightLight.IsEnabled);
                    return;
                }
                if (_popup is { IsVisible: true })
                {
                    _popup.HidePopup();
                    return;
                }
                var rect = GetTrayIconRect();
                if (rect.HasValue)
                {
                    int cx = (rect.Value.Left + rect.Value.Right) / 2;
                    int cy = (rect.Value.Top + rect.Value.Bottom) / 2;
                    ShowPopup(cx, cy);
                }
                else
                {
                    GetCursorPos(out var point);
                    ShowPopup(point.X, point.Y);
                }
            })
        };

        UpdateIcon(_nightLight.IsEnabled);

        _nightLight.EnabledChanged += enabled =>
        {
            _dispatcherQueue.TryEnqueue(() => UpdateIcon(enabled));
        };

        // Watch for taskbar theme changes to update icon color
        _uiSettings = new Windows.UI.ViewManagement.UISettings();
        _uiSettings.ColorValuesChanged += (_, _) =>
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                // Force icon re-render by clearing cached icons
                _moonIcon?.Dispose();
                _sunIcon?.Dispose();
                _moonIcon = null;
                _sunIcon = null;
                UpdateIcon(_nightLight.IsEnabled);
            });
        };
    }

    public void Show()
    {
        _trayIcon.ForceCreate();
    }

    private void ShowPopup(int x, int y)
    {
        if (_popup == null)
        {
            _popup = new PopupWindow(_nightLight, _settings);
        }

        _popup.ApplyLayout(_settings.Settings.Layout);
        _popup.ShowAtPosition(x, y);
    }

    private MenuFlyout BuildContextMenu()
    {
        var menu = new MenuFlyout();

        var layoutItem = new MenuFlyoutItem { Text = "Switch Layout", MinWidth = 220 };
        layoutItem.Click += (_, _) =>
        {
            _settings.Settings.Layout = _settings.Settings.Layout == PopupLayout.Horizontal
                ? PopupLayout.Vertical
                : PopupLayout.Horizontal;
            _settings.Save();
        };
        menu.Items.Add(layoutItem);

        var transparentItem = new ToggleMenuFlyoutItem
        {
            Text = "Transparent Style",
            IsChecked = _settings.Settings.Theme == PopupTheme.Transparent,
            MinWidth = 220
        };
        transparentItem.Click += (_, _) =>
        {
            _settings.Settings.Theme = transparentItem.IsChecked
                ? PopupTheme.Transparent
                : PopupTheme.Auto;
            _settings.Save();
        };
        menu.Items.Add(transparentItem);

        var autoStartItem = new ToggleMenuFlyoutItem
        {
            Text = "Auto-Start with Windows",
            IsChecked = _settings.AutoStartEnabled,
            MinWidth = 220
        };
        autoStartItem.Click += (_, _) =>
        {
            _settings.AutoStartEnabled = autoStartItem.IsChecked;
        };
        menu.Items.Add(autoStartItem);

        menu.Items.Add(new MenuFlyoutSeparator());

        var settingsItem = new MenuFlyoutItem { Text = "Open Night Light Settings", MinWidth = 220 };
        settingsItem.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:nightlight") { UseShellExecute = true }); }
            catch { }
        };
        menu.Items.Add(settingsItem);

        var aboutItem = new MenuFlyoutItem { Text = "About", MinWidth = 220 };
        aboutItem.Click += (_, _) =>
        {
            var rect = GetTrayIconRect();
            int cx, cy;
            if (rect.HasValue)
            {
                cx = (rect.Value.Left + rect.Value.Right) / 2;
                cy = (rect.Value.Top + rect.Value.Bottom) / 2;
            }
            else
            {
                GetCursorPos(out var pt);
                cx = pt.X;
                cy = pt.Y;
            }
            var about = new AboutWindow();
            about.ShowNearTray(cx, cy);
        };
        menu.Items.Add(aboutItem);

        menu.Items.Add(new MenuFlyoutSeparator());

        var exitItem = new MenuFlyoutItem { Text = "Exit", MinWidth = 220 };
        exitItem.Click += (_, _) =>
        {
            _nightLight.StopWatching();
            Dispose();
            Application.Current.Exit();
        };
        menu.Items.Add(exitItem);

        return menu;
    }

    private Icon? _moonIcon;
    private Icon? _sunIcon;
    private bool _lastIconThemeWasLight;

    private void UpdateIcon(bool nightLightEnabled)
    {
        bool lightTaskbar = IsLightTaskbar();
        if (_moonIcon == null || _sunIcon == null || lightTaskbar != _lastIconThemeWasLight)
        {
            _lastIconThemeWasLight = lightTaskbar;
            _moonIcon?.Dispose();
            _sunIcon?.Dispose();
            var iconColor = lightTaskbar ? Color.Black : Color.White;
            _moonIcon = RenderGlyphIcon("\uE708", iconColor);
            _sunIcon = RenderGlyphIcon("\uE706", iconColor);
        }

        _trayIcon.UpdateIcon(nightLightEnabled ? _moonIcon : _sunIcon);
        _trayIcon.ToolTipText = nightLightEnabled ? "NightTray - Night Light On" : "NightTray - Night Light Off";
    }

    private static bool IsLightTaskbar()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int val && val == 1;
        }
        catch { return false; }
    }

    private static Icon RenderGlyphIcon(string glyph, Color color)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        using var font = new Font("Segoe MDL2 Assets", 28, FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);

        var measure = g.MeasureString(glyph, font);
        float x = (size - measure.Width) / 2;
        float y = (size - measure.Height) / 2;
        g.DrawString(glyph, font, brush, x, y);

        IntPtr hIcon = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(hIcon).Clone();
        DestroyIcon(hIcon);
        return icon;
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private const int VK_CONTROL = 0x11;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    private RECT? GetTrayIconRect()
    {
        try
        {
            var trayIcon = _trayIcon.TrayIcon;
            var id = new NOTIFYICONIDENTIFIER
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
                hWnd = trayIcon.WindowHandle,
                guidItem = trayIcon.Id,
            };
            if (Shell_NotifyIconGetRect(ref id, out var rect) == 0)
                return rect;
        }
        catch { }
        return null;
    }

    public void Dispose()
    {
        _popup?.Close();
        _moonIcon?.Dispose();
        _sunIcon?.Dispose();
        _trayIcon.Dispose();
    }
}

internal sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public RelayCommand(Action execute) => _execute = execute;
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => _execute();
}
