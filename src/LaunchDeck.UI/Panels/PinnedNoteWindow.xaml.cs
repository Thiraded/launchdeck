using System.Windows;
using System.Windows.Controls.Primitives;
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

    public event EventHandler<(string LocalId, double Left, double Top, double Width, double Height)>? BoundsSaved;
    public event EventHandler<string>? DoneRequested;
    public event EventHandler<string>? UnpinRequested;

    public PinnedNoteWindow(StickyTaskItem task)
    {
        _task = task;
        InitializeComponent();

        ApplyTask(task);
        ApplyInitialBounds(task);

        DragHeader.MouseLeftButtonDown += OnHeaderMouseDown;
        ResizeThumb.DragDelta += OnResizeDragDelta;
        ResizeThumb.DragCompleted += (_, _) => RaiseBoundsSaved();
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
        CountdownText.Text = ReminderScheduler.FormatCountdown(_task.RemindAtUtc, now);
        CountdownBadge.Visibility = Visibility.Visible;

        bool isOverdue = _task.RemindAtUtc.Value <= now;
        if (isOverdue)
        {
            CountdownBadge.Background = new SolidColorBrush(Color.FromArgb(42, 220, 38, 38));
            CountdownBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(120, 220, 38, 38));
            var danger = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            CountdownText.Foreground = danger;
            CountdownIcon.Foreground = danger;
        }
        else
        {
            CountdownBadge.Background = new SolidColorBrush(Color.FromArgb(36, 146, 64, 14));
            CountdownBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(85, 180, 83, 9));
            var ink = new SolidColorBrush(Color.FromRgb(146, 64, 14));
            CountdownText.Foreground = ink;
            CountdownIcon.Foreground = ink;
        }
    }

    private void ApplyInitialBounds(StickyTaskItem task)
    {
        if (task.PinnedWidth.HasValue && task.PinnedWidth.Value >= MinWidth)
        {
            Width = Math.Min(task.PinnedWidth.Value, 700);
        }
        if (task.PinnedHeight.HasValue && task.PinnedHeight.Value >= MinHeight)
        {
            Height = Math.Min(task.PinnedHeight.Value, 700);
        }

        Rect work = SystemParameters.WorkArea;
        if (task.PinnedX.HasValue && task.PinnedY.HasValue)
        {
            Left = Math.Clamp(task.PinnedX.Value, work.Left, Math.Max(work.Left, work.Right - Width));
            Top = Math.Clamp(task.PinnedY.Value, work.Top, Math.Max(work.Top, work.Bottom - Height));
        }
        else
        {
            Left = Math.Max(work.Left, work.Right - Width - 26);
            Top = work.Top + 60;
        }
    }

    private void OnResizeDragDelta(object sender, DragDeltaEventArgs e)
    {
        double nextW = Math.Clamp(Width + e.HorizontalChange, MinWidth, 700);
        double nextH = Math.Clamp(Height + e.VerticalChange, MinHeight, 700);
        Width = Math.Round(nextW);
        Height = Math.Round(nextH);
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
            RaiseBoundsSaved();
        }
    }

    private void RaiseBoundsSaved()
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        BoundsSaved?.Invoke(this, (LocalId, Math.Round(Left), Math.Round(Top), Math.Round(w), Math.Round(h)));
    }

    private static bool IsInsideButton(DependencyObject element)
    {
        DependencyObject? cur = element;
        while (cur is not null)
        {
            if (cur is ButtonBase)
            {
                return true;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }
}
