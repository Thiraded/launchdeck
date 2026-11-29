using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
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

    public event EventHandler? ExitRequested;

    public SpeedDialWindow(FlowCoordinator coordinator, FloatingLauncherWindow launcher)
    {
        _coordinator = coordinator;
        _launcher = launcher;
        InitializeComponent();

        BuildItems();

        _coordinator.RailVisibilityChanged += (_, open) =>
        {
            if (open)
            {
                ShowAnimated();
            }
            else
            {
                Hide();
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
        Closed += (_, _) => _coordinator.UnregisterHwnd(Win32Topmost.GetWindowHandle(this));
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

    public void ScheduleFocusCheck()
    {
        if (!_coordinator.IsRailOpen)
        {
            return;
        }
        _focusCheckTimer.Stop();
        _focusCheckTimer.Start();
    }

    private void BuildItems()
    {
        ItemsHost.Children.Clear();
        _pillBorders.Clear();
        _iconPlates.Clear();

        foreach (SpeedDialToolDescriptor tool in DeckToolRegistry.SpeedDialTools)
        {
            ItemsHost.Children.Add(CreateToolRow(tool));
        }

        // Opposite-tone Exit action at the bottom of the Speed Dial rail
        ItemsHost.Children.Add(CreateExitRow());
    }

    private FrameworkElement CreateToolRow(SpeedDialToolDescriptor tool)
    {
        var accent = (Color)ColorConverter.ConvertFromString(tool.AccentHex);
        var accentBrush = new SolidColorBrush(accent);

        var row = new Grid
        {
            Margin = new Thickness(0, 0, 0, 10),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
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
            Margin = new Thickness(0, 0, 10, 0),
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
        Grid.SetColumn(pill, 0);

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
        Grid.SetColumn(plate, 1);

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

    private FrameworkElement CreateExitRow()
    {
        var row = new Grid
        {
            Margin = new Thickness(0, 4, 0, 0),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
            RenderTransform = new TranslateTransform(0, 10),
            Opacity = 0
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(240, 40, 20, 26)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(140, 239, 68, 68)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "Exit",
                FontFamily = (FontFamily)FindResource("DeckFontFamily"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(252, 165, 165))
            }
        };
        Grid.SetColumn(pill, 0);

        var plate = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromRgb(220, 38, 38)),
            Margin = new Thickness(2, 0, 2, 0),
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
        Grid.SetColumn(plate, 1);

        row.Children.Add(pill);
        row.Children.Add(plate);

        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _coordinator.CollapseAll();
            ExitRequested?.Invoke(this, EventArgs.Empty);
        };

        return row;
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
    }

    public Rect GetCombinedAnchorBounds()
    {
        Rect fab = _launcher.GetAnchorBounds();
        if (!IsVisible)
        {
            return fab;
        }
        return Rect.Union(fab, new Rect(Left, Top, ActualWidth > 0 ? ActualWidth : Width, ActualHeight));
    }

    public void RepositionNearLauncher()
    {
        UpdateLayout();
        Rect fab = _launcher.GetAnchorBounds();
        Rect work = Win32Topmost.GetWorkAreaForPoint(new Point(fab.Left + fab.Width / 2, fab.Top + fab.Height / 2), this);

        double railH = ActualHeight > 0 ? ActualHeight : 280;
        double left = Math.Clamp(fab.Right - Width + 10, work.Left, Math.Max(work.Left, work.Right - Width));
        double topAbove = fab.Top - railH - 4;
        double top = topAbove >= work.Top
            ? topAbove
            : Math.Min(work.Bottom - railH, fab.Bottom + 4);

        Left = Math.Round(left);
        Top = Math.Round(top);
    }

    private void ShowAnimated()
    {
        RefreshActiveIndicators();
        if (!IsVisible)
        {
            Show();
        }
        RepositionNearLauncher();
        Win32Topmost.ApplyTopmost(this);
        Activate();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        int index = 0;
        for (int i = ItemsHost.Children.Count - 1; i >= 0; i--)
        {
            if (ItemsHost.Children[i] is FrameworkElement row && row.RenderTransform is TranslateTransform tt)
            {
                var delay = TimeSpan.FromMilliseconds(index * 24);
                row.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
                {
                    BeginTime = delay,
                    EasingFunction = ease
                });
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(170))
                {
                    BeginTime = delay,
                    EasingFunction = ease
                });
                index++;
            }
        }
    }
}
