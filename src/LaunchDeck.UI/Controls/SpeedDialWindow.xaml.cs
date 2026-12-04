using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LaunchDeck.Core.Models;
using LaunchDeck.UI.Interop;
using LaunchDeck.UI.Services;

namespace LaunchDeck.UI.Controls;

public partial class SpeedDialWindow : Window
{
    private readonly FlowCoordinator _coordinator;
    private readonly FloatingLauncherWindow _launcher;
    private readonly Dictionary<DeckToolId, Border> _pillBorders = [];
    private readonly Dictionary<DeckToolId, Border> _iconPlates = [];
    private readonly DispatcherTimer _focusCheckTimer;
    private readonly Window _settingsWindow;
    private readonly Window _exitWindow;
    private Border? _settingsPlate;
    private Ellipse? _updateBadge;
    private bool _hasUpdateBadge;
    private bool _isLeftSide;
    private bool _lastExpandUp = true;

    public event EventHandler? ExitRequested;

    public SpeedDialWindow(FlowCoordinator coordinator, FloatingLauncherWindow launcher)
    {
        _coordinator = coordinator;
        _launcher = launcher;
        InitializeComponent();

        _settingsWindow = CreateSatelliteWindow("LaunchDeck Settings Rail");
        _exitWindow = CreateSatelliteWindow("LaunchDeck Exit Rail");

        BuildMainItems(_isLeftSide);
        BuildSettingsContent();
        BuildExitContent();

        _coordinator.RailVisibilityChanged += (_, open) =>
        {
            if (open)
            {
                ShowAnimated();
            }
            else
            {
                HideAll();
            }
        };
        _coordinator.StateChanged += (_, _) => RefreshActiveIndicators();
        _launcher.PositionChanged += (_, _) =>
        {
            if (IsVisible)
            {
                RepositionNearLauncher();
            }
        };

        _focusCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(75) };
        _focusCheckTimer.Tick += (_, _) =>
        {
            _focusCheckTimer.Stop();
            _coordinator.HandleExternalFocusCheck(Win32Topmost.GetForegroundWindowHandle());
        };

        SourceInitialized += (_, _) =>
        {
            Win32Topmost.HideFromAltTab(this);
            _coordinator.RegisterHwnd(Win32Topmost.GetWindowHandle(this));
            Win32Topmost.ApplyTopmost(this);
        };
        Closed += (_, _) =>
        {
            _coordinator.UnregisterHwnd(Win32Topmost.GetWindowHandle(this));
            CloseSatelliteSafely(_settingsWindow);
            CloseSatelliteSafely(_exitWindow);
        };
        Deactivated += (_, _) => ScheduleFocusCheck();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _coordinator.HandleEscape();
                e.Handled = true;
            }
        };
    }

    private Window CreateSatelliteWindow(string title)
    {
        var win = new Window
        {
            Title = title,
            Width = 52,
            Height = 52,
            MinWidth = 0,
            MinHeight = 0,
            SizeToContent = SizeToContent.Manual,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true
        };

        win.SourceInitialized += (_, _) =>
        {
            Win32Topmost.HideFromAltTab(win);
            _coordinator.RegisterHwnd(Win32Topmost.GetWindowHandle(win));
            Win32Topmost.ApplyTopmost(win);
        };
        win.Closed += (_, _) => _coordinator.UnregisterHwnd(Win32Topmost.GetWindowHandle(win));
        win.Deactivated += (_, _) => ScheduleFocusCheck();
        win.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _coordinator.HandleEscape();
                e.Handled = true;
            }
        };

        return win;
    }

    private static void CloseSatelliteSafely(Window win)
    {
        try
        {
            if (win.IsLoaded)
            {
                win.Close();
            }
        }
        catch
        {
            // Ignore shutdown races during application exit.
        }
    }

    public void ScheduleFocusCheck()
    {
        if (!_coordinator.IsRailOpen)
        {
            return;
        }
        _focusCheckTimer.Stop();
        _focusCheckTimer.Start();
    }

    private void BuildMainItems(bool isLeftSide)
    {
        ItemsHost.Children.Clear();
        _pillBorders.Clear();
        _iconPlates.Clear();

        foreach (SpeedDialToolDescriptor tool in DeckToolRegistry.SpeedDialTools)
        {
            ItemsHost.Children.Add(CreateToolRow(tool, isLeftSide));
        }
    }

    public void SetUpdateAvailableBadge(bool available)
    {
        _hasUpdateBadge = available;
        if (_updateBadge is not null)
        {
            _updateBadge.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private FrameworkElement CreateToolRow(SpeedDialToolDescriptor tool, bool isLeftSide)
    {
        var accent = (Color)ColorConverter.ConvertFromString(tool.AccentHex);
        var accentBrush = new SolidColorBrush(accent);

        var row = new Grid
        {
            Margin = new Thickness(0, 0, 0, 10),
            Cursor = Cursors.Hand,
            HorizontalAlignment = isLeftSide ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            RenderTransform = new TranslateTransform(0, 10),
            Opacity = 0
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(240, 22, 27, 40)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(43, 53, 75)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 6, 12, 6),
            Margin = isLeftSide ? new Thickness(10, 0, 0, 0) : new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = tool.Label,
                FontFamily = (FontFamily)FindResource("DeckFontFamily"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            }
        };

        var plate = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(22),
            Background = accentBrush,
            BorderThickness = new Thickness(2),
            BorderBrush = Brushes.Transparent,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 10,
                ShadowDepth = 2,
                Opacity = 0.4,
                RenderingBias = RenderingBias.Performance
            },
            Child = new TextBlock
            {
                Text = tool.Glyph,
                FontFamily = (FontFamily)FindResource("DeckGlyphFontFamily"),
                FontSize = 17,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        if (isLeftSide)
        {
            Grid.SetColumn(plate, 0);
            Grid.SetColumn(pill, 1);
        }
        else
        {
            Grid.SetColumn(pill, 0);
            Grid.SetColumn(plate, 1);
        }

        row.Children.Add(pill);
        row.Children.Add(plate);

        _pillBorders[tool.Id] = pill;
        _iconPlates[tool.Id] = plate;

        row.MouseEnter += (_, _) =>
        {
            pill.Background = new SolidColorBrush(Color.FromRgb(33, 42, 62));
        };
        row.MouseLeave += (_, _) => RefreshActiveIndicators();
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            // Continuous flow: selecting a tool NEVER closes the Speed Dial rail.
            _coordinator.SelectTool(tool.Id);
        };

        return row;
    }

    private void BuildSettingsContent()
    {
        var settingsPlate = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
            BorderThickness = new Thickness(2),
            BorderBrush = Brushes.Transparent,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 10,
                ShadowDepth = 2,
                Opacity = 0.4,
                RenderingBias = RenderingBias.Performance
            },
            Child = new TextBlock
            {
                Text = "\uE713",
                FontFamily = (FontFamily)FindResource("DeckGlyphFontFamily"),
                FontSize = 15,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var updateBadge = new Ellipse
        {
            Width = 10,
            Height = 10,
            Fill = new SolidColorBrush(Color.FromRgb(34, 197, 94)),
            Stroke = new SolidColorBrush(Color.FromRgb(15, 19, 28)),
            StrokeThickness = 1.5,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = _hasUpdateBadge ? Visibility.Visible : Visibility.Collapsed
        };

        var settingsHost = new Grid
        {
            Width = 40,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = "Settings",
            RenderTransform = new TranslateTransform(0, 6),
            Opacity = 1
        };
        settingsHost.Children.Add(settingsPlate);
        settingsHost.Children.Add(updateBadge);

        _settingsPlate = settingsPlate;
        _updateBadge = updateBadge;

        settingsHost.MouseEnter += (_, _) =>
        {
            if (_coordinator.ActiveTool != DeckToolId.Settings)
            {
                settingsPlate.Background = new SolidColorBrush(Color.FromRgb(71, 85, 105));
            }
        };
        settingsHost.MouseLeave += (_, _) => RefreshActiveIndicators();
        settingsHost.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _coordinator.SelectTool(DeckToolId.Settings);
        };

        _settingsWindow.Content = settingsHost;
    }

    private void BuildExitContent()
    {
        var exitPlate = new Border
        {
            Width = 40,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromRgb(220, 38, 38)),
            Cursor = Cursors.Hand,
            ToolTip = "Exit",
            RenderTransform = new TranslateTransform(0, 6),
            Opacity = 1,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 10,
                ShadowDepth = 2,
                Opacity = 0.4,
                RenderingBias = RenderingBias.Performance
            },
            Child = new TextBlock
            {
                Text = "\uE7E8",
                FontFamily = (FontFamily)FindResource("DeckGlyphFontFamily"),
                FontSize = 15,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        exitPlate.MouseEnter += (_, _) =>
        {
            exitPlate.Background = new SolidColorBrush(Color.FromRgb(239, 68, 68));
        };
        exitPlate.MouseLeave += (_, _) =>
        {
            exitPlate.Background = new SolidColorBrush(Color.FromRgb(220, 38, 38));
        };
        exitPlate.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _coordinator.CollapseAll();
            ExitRequested?.Invoke(this, EventArgs.Empty);
        };

        _exitWindow.Content = exitPlate;
    }

    private void RefreshActiveIndicators()
    {
        foreach (SpeedDialToolDescriptor tool in DeckToolRegistry.SpeedDialTools)
        {
            bool active = _coordinator.ActiveTool == tool.Id;
            if (_pillBorders.TryGetValue(tool.Id, out var pill))
            {
                pill.Background = active
                    ? new SolidColorBrush(Color.FromRgb(38, 52, 82))
                    : new SolidColorBrush(Color.FromArgb(240, 22, 27, 40));
                pill.BorderBrush = active
                    ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(tool.AccentHex))
                    : new SolidColorBrush(Color.FromRgb(43, 53, 75));
            }
            if (_iconPlates.TryGetValue(tool.Id, out var plate))
            {
                plate.BorderBrush = active ? Brushes.White : Brushes.Transparent;
            }
        }

        bool settingsActive = _coordinator.ActiveTool == DeckToolId.Settings;
        if (_settingsPlate is not null)
        {
            _settingsPlate.Background = settingsActive
                ? new SolidColorBrush(Color.FromRgb(79, 140, 255))
                : new SolidColorBrush(Color.FromRgb(51, 65, 85));
            _settingsPlate.BorderBrush = settingsActive ? Brushes.White : Brushes.Transparent;
        }
    }

    public Rect GetCombinedAnchorBounds()
    {
        Rect combined = _launcher.GetAnchorBounds();
        if (IsVisible)
        {
            combined = Rect.Union(combined, GetWindowBounds(this, 220, 260));
        }
        if (_settingsWindow.IsVisible)
        {
            combined = Rect.Union(combined, GetWindowBounds(_settingsWindow, 52, 52));
        }
        if (_exitWindow.IsVisible)
        {
            combined = Rect.Union(combined, GetWindowBounds(_exitWindow, 52, 52));
        }
        return combined;
    }

    private static Rect GetWindowBounds(Window win, double fallbackWidth, double fallbackHeight)
    {
        double w = win.ActualWidth > 0 ? win.ActualWidth : fallbackWidth;
        double h = win.ActualHeight > 0 ? win.ActualHeight : fallbackHeight;
        return new Rect(win.Left, win.Top, w, h);
    }

    public void RepositionNearLauncher()
    {
        Rect fab = _launcher.GetAnchorBounds();
        Rect work = Win32Topmost.GetWorkAreaForPoint(new Point(fab.Left + fab.Width / 2, fab.Top + fab.Height / 2), this);

        bool isLeftSide = (fab.Left + fab.Width / 2.0) < (work.Left + work.Width / 2.0);
        if (isLeftSide != _isLeftSide)
        {
            _isLeftSide = isLeftSide;
            BuildMainItems(_isLeftSide);
            RefreshActiveIndicators();
        }

        UpdateLayout();
        _settingsWindow.UpdateLayout();
        _exitWindow.UpdateLayout();

        double mainW = ActualWidth > 0 ? ActualWidth : 220;
        double mainH = ActualHeight > 0 ? ActualHeight : 260;
        const double settingsW = 52;
        const double settingsH = 52;
        const double exitW = 52;
        const double exitH = 52;

        SpeedDialLayoutResult layout = SpeedDialLayoutCalculator.ComputeLayout(
            new RectD(fab.Left, fab.Top, fab.Width, fab.Height),
            new RectD(work.Left, work.Top, work.Width, work.Height),
            mainW,
            mainH,
            exitW,
            exitH,
            settingsW,
            settingsH,
            gap: 2.0);

        _lastExpandUp = layout.ExpandUp;

        Left = layout.MainRail.Left;
        Top = layout.MainRail.Top;

        _settingsWindow.Left = layout.SettingsRail.Left;
        _settingsWindow.Top = layout.SettingsRail.Top;

        _exitWindow.Left = layout.ExitRail.Left;
        _exitWindow.Top = layout.ExitRail.Top;
    }

    private void HideAll()
    {
        Hide();
        _settingsWindow.Hide();
        _exitWindow.Hide();
    }

    private void ShowAnimated()
    {
        RefreshActiveIndicators();
        if (!IsVisible)
        {
            Show();
        }
        if (!_settingsWindow.IsVisible)
        {
            _settingsWindow.Show();
        }
        if (!_exitWindow.IsVisible)
        {
            _exitWindow.Show();
        }

        RepositionNearLauncher();
        Win32Topmost.ApplyTopmost(this);
        Win32Topmost.ApplyTopmost(_settingsWindow);
        Win32Topmost.ApplyTopmost(_exitWindow);
        Activate();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        double startY = _lastExpandUp ? 12 : -12;
        int index = 0;

        if (_lastExpandUp)
        {
            for (int i = ItemsHost.Children.Count - 1; i >= 0; i--)
            {
                AnimateRow(ItemsHost.Children[i], index++, startY, ease);
            }
        }
        else
        {
            for (int i = 0; i < ItemsHost.Children.Count; i++)
            {
                AnimateRow(ItemsHost.Children[i], index++, startY, ease);
            }
        }

        AnimateSatellite(_settingsWindow.Content as FrameworkElement, _isLeftSide ? -10 : 10, ease);
        AnimateSatellite(_exitWindow.Content as FrameworkElement, _lastExpandUp ? -8 : 8, ease);
    }

    private static void AnimateRow(UIElement child, int index, double startY, IEasingFunction ease)
    {
        if (child is FrameworkElement row && row.RenderTransform is TranslateTransform tt)
        {
            var delay = TimeSpan.FromMilliseconds(index * 24);
            row.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
            {
                BeginTime = delay,
                EasingFunction = ease
            });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startY, 0, TimeSpan.FromMilliseconds(170))
            {
                BeginTime = delay,
                EasingFunction = ease
            });
        }
    }

    private static void AnimateSatellite(FrameworkElement? root, double startOffset, IEasingFunction ease)
    {
        if (root is null)
        {
            return;
        }
        root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = ease
        });
        if (root.RenderTransform is TranslateTransform tt)
        {
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startOffset, 0, TimeSpan.FromMilliseconds(170))
            {
                EasingFunction = ease
            });
        }
    }
}
