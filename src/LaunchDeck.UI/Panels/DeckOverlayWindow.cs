using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LaunchDeck.UI.Interop;

namespace LaunchDeck.UI.Panels;

/// <summary>
/// Fullscreen darkened overlay base window sharing DesignSystem tokens and fade transitions.
/// </summary>
public abstract class DeckOverlayWindow : Window
{
    private bool _closing;

    protected DeckOverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(228, 7, 10, 16));
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;

        if (Application.Current?.TryFindResource("DeckFontFamily") is FontFamily ff)
        {
            FontFamily = ff;
        }

        Rect bounds = Win32Topmost.GetVirtualScreenBounds();
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;

        SourceInitialized += (_, _) =>
        {
            Win32Topmost.HideFromAltTab(this);
            Win32Topmost.ApplyTopmost(this);
        };
    }

    public void ShowOverlay()
    {
        _closing = false;
        Opacity = 0;
        Show();
        Activate();
        Focus();
        Win32Topmost.ApplyTopmost(this);

        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(OpacityProperty, fadeIn);
    }

    public void DismissOverlay()
    {
        if (_closing)
        {
            return;
        }
        _closing = true;

        var fadeOut = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fadeOut);
    }
}
