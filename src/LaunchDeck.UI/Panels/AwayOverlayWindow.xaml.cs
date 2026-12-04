using System.Windows.Input;
using System.Windows.Threading;

namespace LaunchDeck.UI.Panels;

public partial class AwayOverlayWindow : DeckOverlayWindow
{
    private readonly DateTime _startedAt;
    private readonly DispatcherTimer _timer;

    public AwayOverlayWindow(string message)
    {
        InitializeComponent();
        _startedAt = DateTime.Now;

        HeaderLabel.Text = $"อาชิไม่อยู่ ไปตั้งแต่ {_startedAt:HH:mm}";
        MessageLabel.Text = string.IsNullOrWhiteSpace(message) ? "Away from keyboard" : message.Trim();
        UpdateElapsed();

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += (_, _) => UpdateElapsed();
        _timer.Start();

        Closed += (_, _) => _timer.Stop();
        MouseDown += (_, _) => DismissOverlay();
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.Space or Key.Enter)
            {
                DismissOverlay();
                e.Handled = true;
            }
        };
    }

    private void UpdateElapsed()
    {
        TimeSpan elapsed = DateTime.Now - _startedAt;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        ElapsedLabel.Text = $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:D2} นาที";
    }
}
