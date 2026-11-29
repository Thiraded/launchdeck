using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LaunchDeck.UI.Interop;

namespace LaunchDeck.UI.Panels;

/// <summary>
/// Unified OOP base window for all LaunchDeck floating panels.
/// Enforces consistent rounded chrome, Thai-ready typography, entrance/exit motion, and Win32 topmost.
/// </summary>
public abstract class DeckPanelWindow : Window
{
    public static readonly DependencyProperty PanelTitleProperty = DependencyProperty.Register(
        nameof(PanelTitle), typeof(string), typeof(DeckPanelWindow), new PropertyMetadata("LaunchDeck"));

    public static readonly DependencyProperty PanelSubtitleProperty = DependencyProperty.Register(
        nameof(PanelSubtitle), typeof(string), typeof(DeckPanelWindow), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty PanelGlyphProperty = DependencyProperty.Register(
        nameof(PanelGlyph), typeof(string), typeof(DeckPanelWindow), new PropertyMetadata("\uE945"));

    public static readonly DependencyProperty HeaderActionsProperty = DependencyProperty.Register(
        nameof(HeaderActions), typeof(object), typeof(DeckPanelWindow), new PropertyMetadata(null));

    private readonly TranslateTransform _slideTransform = new();
    private bool _isDragging;

    public event EventHandler? CloseRequested;

    public string PanelTitle
    {
        get => (string)GetValue(PanelTitleProperty);
        set => SetValue(PanelTitleProperty, value);
    }

    public string PanelSubtitle
    {
        get => (string)GetValue(PanelSubtitleProperty);
        set => SetValue(PanelSubtitleProperty, value);
    }

    public string PanelGlyph
    {
        get => (string)GetValue(PanelGlyphProperty);
        set => SetValue(PanelGlyphProperty, value);
    }

    public object? HeaderActions
    {
        get => GetValue(HeaderActionsProperty);
        set => SetValue(HeaderActionsProperty, value);
    }

    protected DeckPanelWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        RenderTransform = _slideTransform;

        if (Application.Current?.TryFindResource("DeckPanelWindowStyle") is Style panelStyle)
        {
            Style = panelStyle;
        }

        SourceInitialized += (_, _) =>
        {
            Win32Topmost.HideFromAltTab(this);
            Win32Topmost.ApplyTopmost(this);
        };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        if (GetTemplateChild("PART_CloseButton") is Button closeBtn)
        {
            closeBtn.Click += (_, _) => RequestClose();
        }

        if (GetTemplateChild("PART_HeaderDragZone") is FrameworkElement dragZone)
        {
            dragZone.MouseLeftButtonDown += OnHeaderMouseLeftButtonDown;
        }
    }

    protected virtual void RequestClose()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        HideAnimated();
    }

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        // Ignore clicks on buttons hosted inside HeaderActions or the close button.
        if (e.OriginalSource is DependencyObject src && IsInsideButton(src))
        {
            return;
        }

        _isDragging = true;
        try
        {
            DragMove();
        }
        finally
        {
            _isDragging = false;
            Win32Topmost.ApplyTopmost(this);
        }
    }

    private static bool IsInsideButton(DependencyObject element)
    {
        DependencyObject? cur = element;
        while (cur is not null)
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase)
            {
                return true;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    public void EnsureTopmost()
    {
        if (!_isDragging && IsVisible)
        {
            Win32Topmost.ApplyTopmost(this);
        }
    }

    public void PositionNear(Rect anchorBounds)
    {
        var workArea = Win32Topmost.GetWorkAreaForPoint(
            new Point(anchorBounds.Left + anchorBounds.Width / 2, anchorBounds.Top + anchorBounds.Height / 2),
            this);
        double panelW = double.IsNaN(Width) || Width <= 0 ? (ActualWidth > 0 ? ActualWidth : 460) : Width;
        double panelH = double.IsNaN(Height) || Height <= 0 ? (ActualHeight > 0 ? ActualHeight : 540) : Height;

        Point pos = ComputeAnchorPosition(anchorBounds, new Size(panelW, panelH), workArea);
        Left = pos.X;
        Top = pos.Y;
    }

    /// <summary>
    /// Computes clamped panel coordinates beside an anchor (FAB/SpeedDial) with zero overlap.
    /// </summary>
    public static Point ComputeAnchorPosition(Rect anchorBounds, Size panelSize, Rect workArea, double gap = 14)
    {
        // Prefer placing to the left of the anchor; flip to right if left overflows.
        double left = anchorBounds.Left - panelSize.Width - gap;
        if (left < workArea.Left)
        {
            double rightSide = anchorBounds.Right + gap;
            if (rightSide + panelSize.Width <= workArea.Right)
            {
                left = rightSide;
            }
            else
            {
                left = workArea.Left;
            }
        }

        // Align bottom edge near anchor bottom, then clamp within vertical work area.
        double top = anchorBounds.Bottom - panelSize.Height;
        double maxTop = Math.Max(workArea.Top, workArea.Bottom - panelSize.Height);
        top = Math.Clamp(top, workArea.Top, maxTop);

        double maxLeft = Math.Max(workArea.Left, workArea.Right - panelSize.Width);
        left = Math.Clamp(left, workArea.Left, maxLeft);

        return new Point(Math.Round(left), Math.Round(top));
    }

    public void ShowAnimated()
    {
        BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);

        Opacity = 0;
        _slideTransform.Y = 10;

        if (!IsVisible)
        {
            Show();
        }
        Win32Topmost.ApplyTopmost(this);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
    }

    public void HideAnimated()
    {
        if (!IsVisible)
        {
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fadeOut = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(110)) { EasingFunction = ease };
        fadeOut.Completed += (_, _) =>
        {
            if (Opacity <= 0.05)
            {
                Hide();
            }
        };
        BeginAnimation(OpacityProperty, fadeOut);
    }
}
