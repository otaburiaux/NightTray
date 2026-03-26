using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NightTray.Services;
using Windows.Graphics;
using WinRT.Interop;

namespace NightTray;

public sealed class PopupWindow : Window
{
    private readonly NightLightService _nightLight;
    private readonly SettingsService _settings;
    private readonly AppWindow _appWindow;
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings;
    // UI-thread-only — all reads/writes happen on the DispatcherQueue thread
    private bool _suppressEvents;

    private Button _toggleBtn = null!;
    private FontIcon _toggleIcon = null!;
    private Slider _slider = null!;
    private Button _settingsBtn = null!;

    private Button _toggleBtnV = null!;
    private FontIcon _toggleIconV = null!;
    private Slider _sliderV = null!;
    private Button _settingsBtnV = null!;

    private StackPanel _horizontalPanel = null!;
    private Grid _verticalPanel = null!;
    private Grid _rootGrid = null!;

    private readonly List<Border> _pills = [];
    private readonly List<Button> _iconButtons = [];

    private readonly DispatcherTimer _autoHideTimer;
    private bool _mouseInside;
    private bool _isHiding;

    private static readonly SizeInt32 HorizontalSize = new(270, 52);
    private static readonly SizeInt32 HorizontalSizeTransparent = new(240, 52);
    private static readonly SizeInt32 VerticalSize = new(52, 220);
    private static readonly SizeInt32 VerticalSizeTransparent = new(52, 200);

    public PopupWindow(NightLightService nightLight, SettingsService settings)
    {
        _nightLight = nightLight;
        _settings = settings;

        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        Title = "NightTray";
        SystemBackdrop = new TransparentBackdrop();

        ConfigureWindow();
        MakePopupStyle(hwnd);
        MakeTransparent(hwnd);
        BuildUI();
        ApplyThemeToPills();
        ApplyLayout(_settings.Settings.Layout);
        SyncState();

        _nightLight.EnabledChanged += OnEnabledChanged;
        _nightLight.IntensityChanged += OnIntensityChanged;

        _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _autoHideTimer.Tick += (_, _) =>
        {
            _autoHideTimer.Stop();
            if (!_mouseInside)
                HidePopup();
        };

        // Watch for system theme changes
        _uiSettings = new Windows.UI.ViewManagement.UISettings();
        _uiSettings.ColorValuesChanged += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                ApplyThemeToPills();
            });
        };

        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
                HidePopup();
        };
    }

    private void ConfigureWindow()
    {
        _appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        _appWindow.IsShownInSwitchers = false;

        // Hide all title bar buttons and zero out reserved space
        var titleBar = _appWindow.TitleBar;
        titleBar.SetDragRectangles([]);
        titleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.SetBorderAndTitleBar(false, false);
        }
    }

    private static void MakeTransparent(IntPtr hwnd)
    {
        // Extend DWM frame into entire client area for transparency
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);

        // Remove any border
        uint noBorder = 0xFFFFFFFE; // DWMWA_COLOR_NONE
        DwmSetWindowAttribute(hwnd, 34, ref noBorder, sizeof(uint)); // DWMWA_BORDER_COLOR = 34
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int Left, Right, Top, Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int pvAttribute, int cbAttribute);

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

    private static void MakePopupStyle(IntPtr hwnd)
    {
        int style = GetWindowLong(hwnd, GWL_STYLE);
        style &= ~(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU);
        style |= WS_POPUP;
        SetWindowLong(hwnd, GWL_STYLE, style);
    }

    private static readonly SolidColorBrush PillFillDark = new(Microsoft.UI.ColorHelper.FromArgb(180, 40, 40, 40));
    private static readonly SolidColorBrush PillStrokeDark = new(Microsoft.UI.ColorHelper.FromArgb(80, 255, 255, 255));
    private static readonly SolidColorBrush PillFillLight = new(Microsoft.UI.ColorHelper.FromArgb(200, 245, 245, 245));
    private static readonly SolidColorBrush PillStrokeLight = new(Microsoft.UI.ColorHelper.FromArgb(80, 0, 0, 0));

    private Border MakePill(UIElement child, bool circular = false)
    {
        var pill = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(circular ? 16 : 18),
            Padding = new Thickness(circular ? 0 : 12, 0, circular ? 0 : 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Tag = circular ? "circular" : "slider",
        };
        if (circular)
        {
            pill.Width = 32;
            pill.Height = 32;
        }
        pill.Child = child;
        _pills.Add(pill);
        return pill;
    }

    private bool IsLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int val && val == 1;
        }
        catch { return false; }
    }

    private static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);

    private void StyleIconButtons()
    {
        bool light = IsLightTheme();
        var hoverBg = new SolidColorBrush(light
            ? Microsoft.UI.ColorHelper.FromArgb(40, 0, 0, 0)
            : Microsoft.UI.ColorHelper.FromArgb(40, 255, 255, 255));
        var pressedBg = new SolidColorBrush(light
            ? Microsoft.UI.ColorHelper.FromArgb(60, 0, 0, 0)
            : Microsoft.UI.ColorHelper.FromArgb(60, 255, 255, 255));
        foreach (var btn in _iconButtons)
        {
            btn.Resources["ButtonBackgroundPointerOver"] = hoverBg;
            btn.Resources["ButtonBackgroundPressed"] = pressedBg;
            btn.Resources["ButtonBorderBrushPointerOver"] = TransparentBrush;
            btn.Resources["ButtonBorderBrushPressed"] = TransparentBrush;

            var current = btn.RequestedTheme;
            btn.RequestedTheme = current == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
            btn.RequestedTheme = current;
        }
    }

    private void StyleSlider(Slider slider)
    {
        bool light = IsLightTheme();
        var thumbColor = light
            ? Microsoft.UI.ColorHelper.FromArgb(255, 50, 50, 50)
            : Microsoft.UI.ColorHelper.FromArgb(255, 255, 255, 255);
        var trackFillColor = light
            ? Microsoft.UI.ColorHelper.FromArgb(255, 80, 80, 80)
            : Microsoft.UI.ColorHelper.FromArgb(255, 220, 220, 220);
        var trackBgColor = light
            ? Microsoft.UI.ColorHelper.FromArgb(60, 0, 0, 0)
            : Microsoft.UI.ColorHelper.FromArgb(60, 255, 255, 255);

        slider.Resources["SliderThumbBackground"] = new SolidColorBrush(thumbColor);
        slider.Resources["SliderThumbBackgroundPointerOver"] = new SolidColorBrush(thumbColor);
        slider.Resources["SliderThumbBackgroundPressed"] = new SolidColorBrush(thumbColor);
        slider.Resources["SliderTrackValueFill"] = new SolidColorBrush(trackFillColor);
        slider.Resources["SliderTrackValueFillPointerOver"] = new SolidColorBrush(trackFillColor);
        slider.Resources["SliderTrackValueFillPressed"] = new SolidColorBrush(trackFillColor);
        slider.Resources["SliderTrackFill"] = new SolidColorBrush(trackBgColor);
        slider.Resources["SliderTrackFillPointerOver"] = new SolidColorBrush(trackBgColor);
        slider.Resources["SliderTrackFillPressed"] = new SolidColorBrush(trackBgColor);

        // Force template re-read by toggling RequestedTheme
        var current = slider.RequestedTheme;
        slider.RequestedTheme = current == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        slider.RequestedTheme = current;
    }

    private void ApplyThemeToPills()
    {
        bool transparent = _settings.Settings.Theme == PopupTheme.Transparent;

        if (transparent)
        {
            foreach (var pill in _pills)
            {
                pill.Background = TransparentBrush;
                pill.BorderBrush = TransparentBrush;
                var tag = pill.Tag as string;
                pill.Padding = tag == "slider-v"
                    ? new Thickness(0, 4, 0, 4)
                    : new Thickness(0);
            }
            _horizontalPanel.Spacing = 2;
            _horizontalPanel.Padding = new Thickness(0);
            _verticalPanel.RowSpacing = 0;
            _verticalPanel.Padding = new Thickness(0, 6, 0, 0);
            _verticalPanel.RowDefinitions[1].Height = GridLength.Auto;
            StyleSlider(_slider);
            StyleSlider(_sliderV);
            StyleIconButtons();
            return;
        }

        bool light = IsLightTheme();
        var fill = light ? PillFillLight : PillFillDark;
        var stroke = light ? PillStrokeLight : PillStrokeDark;
        foreach (var pill in _pills)
        {
            pill.Background = fill;
            pill.BorderBrush = stroke;
            var tag = pill.Tag as string;
            pill.Padding = tag switch
            {
                "circular" => new Thickness(0),
                "slider-v" => new Thickness(0, 12, 0, 12),
                _ => new Thickness(12, 0, 12, 0),
            };
        }
        _horizontalPanel.Spacing = 4;
        _horizontalPanel.Padding = new Thickness(4, 0, 4, 0);
        _verticalPanel.RowSpacing = 4;
        _verticalPanel.Padding = new Thickness(0, 10, 0, 10);
        _verticalPanel.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
        StyleSlider(_slider);
        StyleSlider(_sliderV);
        StyleIconButtons();
    }

    private Button MakeIconButton(string glyph, double size, string tooltip, RoutedEventHandler click)
    {
        var icon = new FontIcon { Glyph = glyph, FontSize = size };
        var btn = new Button
        {
            Content = icon,
            Padding = new Thickness(4),
            MinWidth = 0,
            MinHeight = 0,
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        ToolTipService.SetToolTip(btn, tooltip);
        btn.Click += click;
        _iconButtons.Add(btn);
        return btn;
    }

    private void BuildUI()
    {
        var root = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
        _rootGrid = root;
        root.PointerEntered += (_, _) =>
        {
            _mouseInside = true;
            _autoHideTimer.Stop();
        };
        root.PointerExited += (_, _) =>
        {
            _mouseInside = false;
            _autoHideTimer.Start();
        };

        // === Horizontal: [moon/sun] [---slider---] [gear] ===
        _toggleIcon = new FontIcon { FontSize = 14 };
        _toggleBtn = MakeIconButton("", 14, "Toggle Night Light", OnToggleClick);
        _toggleBtn.Content = _toggleIcon;

        _slider = new Slider
        {
            Minimum = 0, Maximum = 100,
            Width = 150,
            VerticalAlignment = VerticalAlignment.Center,
        };
        StyleSlider(_slider);
        _slider.ValueChanged += OnSliderChanged;

        _settingsBtn = MakeIconButton("\uE713", 12, "Open Night Light Settings", OnSettingsClick);

        _horizontalPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Padding = new Thickness(4, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _horizontalPanel.Children.Add(MakePill(_toggleBtn, circular: true));
        _horizontalPanel.Children.Add(MakePill(_slider));
        _horizontalPanel.Children.Add(MakePill(_settingsBtn, circular: true));

        // === Vertical: [gear] top, [vertical slider] middle, [moon/sun] bottom ===
        _toggleIconV = new FontIcon { FontSize = 14 };
        _toggleBtnV = MakeIconButton("", 14, "Toggle Night Light", OnToggleClick);
        _toggleBtnV.Content = _toggleIconV;

        _sliderV = new Slider
        {
            Minimum = 0, Maximum = 100,
            Orientation = Orientation.Vertical,
            Height = 110,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        StyleSlider(_sliderV);
        _sliderV.ValueChanged += OnSliderChanged;

        _settingsBtnV = MakeIconButton("\uE713", 12, "Open Night Light Settings", OnSettingsClick);

        _verticalPanel = new Grid
        {
            Padding = new Thickness(0, 4, 0, 4),
            RowSpacing = 4,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
        };
        _verticalPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _verticalPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _verticalPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var settingsPill = MakePill(_settingsBtnV, circular: true);
        var sliderPill = MakePill(_sliderV);
        sliderPill.Tag = "slider-v";
        sliderPill.Padding = new Thickness(0, 12, 0, 12);
        sliderPill.CornerRadius = new CornerRadius(18);
        var togglePill = MakePill(_toggleBtnV, circular: true);

        Grid.SetRow(settingsPill, 0);
        Grid.SetRow(sliderPill, 1);
        Grid.SetRow(togglePill, 2);

        _verticalPanel.Children.Add(settingsPill);
        _verticalPanel.Children.Add(sliderPill);
        _verticalPanel.Children.Add(togglePill);

        root.Children.Add(_horizontalPanel);
        root.Children.Add(_verticalPanel);

        Content = root;
    }

    public void ApplyLayout(PopupLayout layout)
    {
        if (layout == PopupLayout.Horizontal)
        {
            _horizontalPanel.Visibility = Visibility.Visible;
            _verticalPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            _horizontalPanel.Visibility = Visibility.Collapsed;
            _verticalPanel.Visibility = Visibility.Visible;
        }
    }

    public bool IsVisible => _appWindow.IsVisible;

    public void ShowAtPosition(int x, int y)
    {
        _isHiding = false;
        _mouseInside = false;
        ApplyThemeToPills();

        bool isTransparent = _settings.Settings.Theme == PopupTheme.Transparent;
        var size = _settings.Settings.Layout == PopupLayout.Horizontal
            ? (isTransparent ? HorizontalSizeTransparent : HorizontalSize)
            : (isTransparent ? VerticalSizeTransparent : VerticalSize);

        _appWindow.Resize(size);
        _appWindow.Move(CalculatePosition(x, y, size));

        // Fade in
        var visual = ElementCompositionPreview.GetElementVisual(_rootGrid);
        visual.Opacity = 0;
        visual.Scale = new Vector3(0.96f, 0.96f, 1f);
        _appWindow.Show();

        var compositor = visual.Compositor;

        var fadeIn = compositor.CreateScalarKeyFrameAnimation();
        fadeIn.InsertKeyFrame(0f, 0f);
        fadeIn.InsertKeyFrame(1f, 1f, compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
        fadeIn.Duration = TimeSpan.FromMilliseconds(180);

        var scaleIn = compositor.CreateVector3KeyFrameAnimation();
        scaleIn.InsertKeyFrame(0f, new Vector3(0.96f, 0.96f, 1f));
        scaleIn.InsertKeyFrame(1f, new Vector3(1f, 1f, 1f), compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
        scaleIn.Duration = TimeSpan.FromMilliseconds(180);

        visual.StartAnimation("Opacity", fadeIn);
        visual.StartAnimation("Scale", scaleIn);
        visual.CenterPoint = new Vector3((float)size.Width / 2, (float)size.Height / 2, 0);

        SyncState();

        // Start auto-hide timer (3 seconds)
        _autoHideTimer.Start();
    }

    public void HidePopup()
    {
        if (_isHiding) return;
        _isHiding = true;
        _autoHideTimer.Stop();

        var visual = ElementCompositionPreview.GetElementVisual(_rootGrid);
        var compositor = visual.Compositor;

        var fadeOut = compositor.CreateScalarKeyFrameAnimation();
        fadeOut.InsertKeyFrame(1f, 0f, compositor.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0f), new Vector2(1f, 0.5f)));
        fadeOut.Duration = TimeSpan.FromMilliseconds(120);

        var scaleOut = compositor.CreateVector3KeyFrameAnimation();
        scaleOut.InsertKeyFrame(1f, new Vector3(0.96f, 0.96f, 1f), compositor.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0f), new Vector2(1f, 0.5f)));
        scaleOut.Duration = TimeSpan.FromMilliseconds(120);

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        visual.StartAnimation("Opacity", fadeOut);
        visual.StartAnimation("Scale", scaleOut);
        batch.End();

        batch.Completed += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(() => _appWindow.Hide());
        };
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    private PointInt32 CalculatePosition(int cursorX, int cursorY, SizeInt32 windowSize)
    {
        // Convert physical cursor pixels to effective (DPI-scaled) pixels
        var monitor = MonitorFromPoint(new POINT { X = cursorX, Y = cursorY }, MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0, out uint dpiX, out _) == 0 && dpiX != 96)
        {
            double scale = 96.0 / dpiX;
            cursorX = (int)(cursorX * scale);
            cursorY = (int)(cursorY * scale);
        }

        var displayArea = DisplayArea.GetFromPoint(new PointInt32(cursorX, cursorY), DisplayAreaFallback.Primary);
        var workArea = displayArea.WorkArea;

        int verticalOffset = _settings.Settings.Layout == PopupLayout.Vertical ? 28 : 10;
        int x = cursorX - windowSize.Width / 2;
        int y = cursorY - windowSize.Height - verticalOffset;

        if (x < workArea.X) x = workArea.X;
        if (x + windowSize.Width > workArea.X + workArea.Width)
            x = workArea.X + workArea.Width - windowSize.Width;
        if (y < workArea.Y)
            y = cursorY + 10;
        if (y + windowSize.Height > workArea.Y + workArea.Height)
            y = workArea.Y + workArea.Height - windowSize.Height;

        return new PointInt32(x, y);
    }

    private void SyncState()
    {
        _suppressEvents = true;
        bool enabled = _nightLight.IsEnabled;
        int intensity = _nightLight.Intensity;

        UpdateToggleIcons(enabled);
        _slider.Value = intensity;
        _sliderV.Value = intensity;
        _suppressEvents = false;
    }

    private void UpdateToggleIcons(bool enabled)
    {
        string glyph = enabled ? "\uE708" : "\uE706";
        _toggleIcon.Glyph = glyph;
        _toggleIconV.Glyph = glyph;
    }

    private void OnEnabledChanged(bool enabled)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _suppressEvents = true;
            UpdateToggleIcons(enabled);
            _suppressEvents = false;
        });
    }

    private void OnIntensityChanged(int intensity)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _suppressEvents = true;
            _slider.Value = intensity;
            _sliderV.Value = intensity;
            _suppressEvents = false;
        });
    }

    private void OnToggleClick(object sender, RoutedEventArgs e)
    {
        bool newState = !_nightLight.IsEnabled;
        _nightLight.SetEnabled(newState);
        UpdateToggleIcons(newState);
    }

    private void OnSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressEvents) return;
        int value = (int)e.NewValue;
        _nightLight.Intensity = value;

        _suppressEvents = true;
        if (!ReferenceEquals(sender, _slider)) _slider.Value = value;
        if (!ReferenceEquals(sender, _sliderV)) _sliderV.Value = value;
        _suppressEvents = false;
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:nightlight") { UseShellExecute = true }); }
        catch { }
        HidePopup();
    }
}

internal sealed partial class TransparentBackdrop : SystemBackdrop
{
    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        var compositor = Microsoft.UI.Xaml.Media.CompositionTarget.GetCompositorForCurrentThread();
        var brush = compositor.CreateColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        connectedTarget.SystemBackdrop = (brush as object as Windows.UI.Composition.CompositionBrush)!;
    }
}
