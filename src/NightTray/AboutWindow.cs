using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace NightTray;

public sealed class AboutWindow : Window
{
    private readonly AppWindow _appWindow;

    private static readonly SizeInt32 WindowSize = new(280, 160);

    public AboutWindow()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        Title = "About NightTray";
        SystemBackdrop = new TransparentBackdrop();

        ConfigureWindow();
        MakePopupStyle(hwnd);
        MakeTransparent(hwnd);
        BuildUI();

        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
                Close();
        };
    }

    public void ShowNearTray(int trayX, int trayY)
    {
        int x = trayX - WindowSize.Width / 2;
        int y = trayY - WindowSize.Height - 16;

        // Clamp to screen bounds
        var area = DisplayArea.GetFromPoint(new PointInt32(trayX, trayY), DisplayAreaFallback.Primary);
        if (area != null)
        {
            var work = area.WorkArea;
            if (x + WindowSize.Width > work.X + work.Width)
                x = work.X + work.Width - WindowSize.Width;
            if (x < work.X) x = work.X;
            if (y < work.Y) y = work.Y;
        }

        _appWindow.MoveAndResize(new RectInt32(x, y, WindowSize.Width, WindowSize.Height));
        _appWindow.Show();
    }

    private void ConfigureWindow()
    {
        _appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        _appWindow.IsShownInSwitchers = false;
        _appWindow.TitleBar.SetDragRectangles([]);
        _appWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.SetBorderAndTitleBar(false, false);
        }
    }

    private void BuildUI()
    {
        bool light = IsLightTheme();
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        var versionStr = version != null ? $"{version.Major}.{version.Minor}.{version.Build}" : "unknown";

        var fillBrush = light
            ? new SolidColorBrush(ColorHelper.FromArgb(220, 245, 245, 245))
            : new SolidColorBrush(ColorHelper.FromArgb(220, 40, 40, 40));
        var strokeBrush = light
            ? new SolidColorBrush(ColorHelper.FromArgb(80, 0, 0, 0))
            : new SolidColorBrush(ColorHelper.FromArgb(80, 255, 255, 255));
        var textBrush = light
            ? new SolidColorBrush(ColorHelper.FromArgb(255, 30, 30, 30))
            : new SolidColorBrush(ColorHelper.FromArgb(255, 230, 230, 230));
        var subtleBrush = light
            ? new SolidColorBrush(ColorHelper.FromArgb(180, 100, 100, 100))
            : new SolidColorBrush(ColorHelper.FromArgb(180, 170, 170, 170));

        var titleBlock = new TextBlock
        {
            Text = "NightTray",
            FontSize = 18,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = textBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var versionBlock = new TextBlock
        {
            Text = $"v{versionStr}",
            FontSize = 13,
            Foreground = subtleBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0),
        };

        var copyrightBlock = new TextBlock
        {
            Text = "Copyright \u00a9 2025 Olivier Taburiaux",
            FontSize = 11,
            Foreground = subtleBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 12, 0, 0),
        };

        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { titleBlock, versionBlock, copyrightBlock },
        };

        var border = new Border
        {
            Background = fillBrush,
            BorderBrush = strokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(24, 20, 24, 20),
            Child = stack,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        var root = new Grid
        {
            Background = new SolidColorBrush(Colors.Transparent),
            Children = { border },
        };

        Content = root;

        // Fade-in animation
        var compositor = ElementCompositionPreview.GetElementVisual(root).Compositor;
        var visual = ElementCompositionPreview.GetElementVisual(root);
        var fadeIn = compositor.CreateScalarKeyFrameAnimation();
        fadeIn.InsertKeyFrame(0f, 0f);
        fadeIn.InsertKeyFrame(1f, 1f);
        fadeIn.Duration = TimeSpan.FromMilliseconds(150);
        visual.StartAnimation("Opacity", fadeIn);
    }

    private static bool IsLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int val && val == 1;
        }
        catch { return false; }
    }

    private static void MakePopupStyle(IntPtr hwnd)
    {
        int style = GetWindowLong(hwnd, GWL_STYLE);
        style &= ~(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU);
        style |= WS_POPUP;
        SetWindowLong(hwnd, GWL_STYLE, style);
    }

    private static void MakeTransparent(IntPtr hwnd)
    {
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        uint noBorder = 0xFFFFFFFE;
        DwmSetWindowAttribute(hwnd, 34, ref noBorder, sizeof(uint));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint pvAttribute, int cbAttribute);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private const int GWL_STYLE = -16;
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_CAPTION = 0x00C00000;
    private const int WS_THICKFRAME = 0x00040000;
    private const int WS_SYSMENU = 0x00080000;
}
