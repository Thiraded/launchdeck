using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using LaunchDeck.UI.Interop;
using LaunchDeck.UI.Services;

namespace LaunchDeck.UI.Controls;

public partial class FloatingLauncherWindow : Window
{
    private const double DragThresholdPx = 5.0;
    private readonly FlowCoordinator _coordinator;
    private readonly DispatcherTimer _topmostTimer;
    private Point _pressScreenPoint;
    private Point _pressWindowOrigin;
    private bool _isMouseDown;
    private bool _didDrag;

    public event EventHandler? PositionChanged;

    public FloatingLauncherWindow(FlowCoordinator coordinator)
    {
        _coordinator = coordinator;
        InitializeComponent();

        RestorePosition();
        _coordinator.RailVisibilityChanged += (_, open) => UpdateGlyph(open);

        SourceInitialized += (_, _) =>
        {
            Win32Topmost.HideFromAltTab(this);
            _coordinator.RegisterHwnd(Win32Topmost.GetWindowHandle(this));
            Win32Topmost.ApplyTopmost(this);
        };
        Closed += (_, _) =>
        {
            _topmostTimer?.Stop();
            _coordinator.UnregisterHwnd(Win32Topmost.GetWindowHandle(this));
        };

        FabCircle.MouseLeftButtonDown += OnFabMouseDown;
        FabCircle.MouseMove += OnFabMouseMove;
        FabCircle.MouseLeftButtonUp += OnFabMouseUp;

        _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _topmostTimer.Tick += (_, _) =>
        {
            if (!_isMouseDown && IsVisible)
            {
                Win32Topmost.ApplyTopmost(this);
            }
        };
        _topmostTimer.Start();
    }

    public Rect GetAnchorBounds() => new(Left + 10, Top + 10, 54, 54);

    public void ResetToDefaultPosition()
    {
        Rect work = SystemParameters.WorkArea;
        Left = work.Right - Width - 22;
        Top = work.Bottom - Height - 28;
        SavePosition();
        PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateGlyph(bool railOpen)
    {
        FabGlyph.Text = railOpen ? "\uE711" : "\uE945"; // Close 'X' vs Lightning bolt
    }

    private void OnFabMouseDown(object sender, MouseButtonEventArgs e)
    {
        _isMouseDown = true;
        _didDrag = false;
        _pressScreenPoint = PointToScreen(e.GetPosition(this));
        _pressWindowOrigin = new Point(Left, Top);
        FabCircle.CaptureMouse();
    }

    private void OnFabMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isMouseDown)
        {
            return;
        }

        Point currentScreen = PointToScreen(e.GetPosition(this));
        double dx = currentScreen.X - _pressScreenPoint.X;
        double dy = currentScreen.Y - _pressScreenPoint.Y;

        if (!_didDrag && Math.Sqrt(dx * dx + dy * dy) < DragThresholdPx)
        {
            return;
        }

        _didDrag = true;
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        double targetLeft = _pressWindowOrigin.X + dx / scaleX;
        double targetTop = _pressWindowOrigin.Y + dy / scaleY;

        Rect virtualBounds = Win32Topmost.GetVirtualScreenBounds();
        Left = Math.Clamp(targetLeft, virtualBounds.Left, virtualBounds.Right - Width);
        Top = Math.Clamp(targetTop, virtualBounds.Top, virtualBounds.Bottom - Height);
        PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnFabMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isMouseDown)
        {
            return;
        }
        _isMouseDown = false;
        FabCircle.ReleaseMouseCapture();
        Win32Topmost.ApplyTopmost(this);

        if (_didDrag)
        {
            SavePosition();
        }
        else
        {
            _coordinator.ToggleLauncher();
        }
    }

    private static string StateFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LaunchDeck",
        "ui-state.json");

    private void RestorePosition()
    {
        try
        {
            if (File.Exists(StateFilePath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(StateFilePath));
                if (doc.RootElement.TryGetProperty("fabLeft", out var l)
                    && doc.RootElement.TryGetProperty("fabTop", out var t))
                {
                    Rect vb = Win32Topmost.GetVirtualScreenBounds();
                    Left = Math.Clamp(l.GetDouble(), vb.Left, vb.Right - Width);
                    Top = Math.Clamp(t.GetDouble(), vb.Top, vb.Bottom - Height);
                    return;
                }
            }
        }
        catch
        {
            // Fall back to bottom-right work area.
        }

        Rect work = SystemParameters.WorkArea;
        Left = work.Right - Width - 22;
        Top = work.Bottom - Height - 28;
    }

    private void SavePosition()
    {
        try
        {
            string? dir = Path.GetDirectoryName(StateFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string json = JsonSerializer.Serialize(new { fabLeft = Left, fabTop = Top });
            File.WriteAllText(StateFilePath, json);
        }
        catch
        {
            // Non-fatal UI preference persistence.
        }
    }
}
