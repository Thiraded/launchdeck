using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaunchDeck.Core.StickyTasks;
using LaunchDeck.UI.Interop;

namespace LaunchDeck.UI.Panels;

public partial class PinnedNoteWindow : Window
{
    private readonly DispatcherTimer _countdownTimer;
    private StickyTaskItem _task;

    public string LocalId => _task.LocalId;

    public event EventHandler<(string LocalId, double Left, double Top)>? PositionSaved;
    public event EventHandler<string>? DoneRequested;
    public event EventHandler<string>? UnpinRequested;

    public PinnedNoteWindow(StickyTaskItem task)
    {
        _task = task;
        InitializeComponent();

        ApplyTask(task);
        ApplyInitialPosition(task);

        DragHeader.MouseLeftButtonDown += OnHeaderMouseDown;
        DoneBtn.Click += (_, _) => DoneRequested?.Invoke(this, LocalId);
        UnpinBtn.Click += (_, _) => UnpinRequested?.Invoke(this, LocalId);

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += (_, _) => RefreshCountdown();
        _countdownTimer.Start();

        SourceInitialized += (_, _) =>
        {
            Win32Topmost.HideFromAltTab(this);
            Win32Topmost.ApplyTopmost(this);
        };
        Closed += (_, _) => _countdownTimer.Stop();
    }

    public void UpdateTask(StickyTaskItem task)
    {
        _task = task;
        ApplyTask(task);
    }

    private void ApplyTask(StickyTaskItem task)
    {
        TitleText.Text = task.Title;
        if (string.IsNullOrWhiteSpace(task.Notes))
        {
            NotesText.Visibility = Visibility.Collapsed;
        }
        else
        {
            NotesText.Text = task.Notes;
            NotesText.Visibility = Visibility.Visible;
        }

        RefreshCountdown();
    }

    private void RefreshCountdown()
    {
        if (!_task.RemindAtUtc.HasValue)
        {
            CountdownBadge.Visibility = Visibility.Collapsed;
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        string countdown = ReminderScheduler.FormatCountdown(_task.RemindAtUtc, now);
        string targetTime = _task.RemindAtUtc.Value.ToLocalTime().ToString("HH:mm");
        bool isOverdue = _task.RemindAtUtc.Value <= now;

        CountdownText.Text = $"{targetTime} • {countdown}";
        CountdownBadge.Visibility = Visibility.Visible;

        if (isOverdue)
        {
            CountdownBadge.Background = new SolidColorBrush(Color.FromArgb(42, 239, 68, 68));
            CountdownBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(120, 239, 68, 68));
            var danger = new SolidColorBrush(Color.FromRgb(248, 113, 113));
            CountdownText.Foreground = danger;
            CountdownIcon.Foreground = danger;
        }
        else
        {
            CountdownBadge.Background = new SolidColorBrush(Color.FromArgb(34, 245, 158, 11));
            CountdownBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(90, 245, 158, 11));
            var amber = new SolidColorBrush(Color.FromRgb(251, 191, 36));
            CountdownText.Foreground = amber;
            CountdownIcon.Foreground = amber;
        }
    }

    private void ApplyInitialPosition(StickyTaskItem task)
    {
        Rect work = SystemParameters.WorkArea;
        if (task.PinnedX.HasValue && task.PinnedY.HasValue)
        {
            Left = Math.Clamp(task.PinnedX.Value, work.Left, Math.Max(work.Left, work.Right - Width));
            Top = Math.Clamp(task.PinnedY.Value, work.Top, Math.Max(work.Top, work.Bottom - 160));
        }
        else
        {
            Left = Math.Max(work.Left, work.Right - Width - 26);
            Top = work.Top + 60;
        }
    }

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        if (e.OriginalSource is DependencyObject src && IsInsideButton(src))
        {
            return;
        }

        try
        {
            DragMove();
        }
        finally
        {
            Win32Topmost.ApplyTopmost(this);
            PositionSaved?.Invoke(this, (LocalId, Math.Round(Left), Math.Round(Top)));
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
}
