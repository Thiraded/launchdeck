using System.Windows;
using LaunchDeck.Core.StickyTasks;
using LaunchDeck.UI.Interop;

namespace LaunchDeck.UI.Panels;

public partial class ReminderToastWindow : Window
{
    public string LocalId { get; }

    public event EventHandler<string>? MarkDoneRequested;
    public event EventHandler<(string LocalId, TimeSpan Duration)>? SnoozeRequested;
    public event EventHandler<string>? DismissRequested;

    public ReminderToastWindow(StickyTaskItem task, int stackIndex = 0)
    {
        LocalId = task.LocalId;
        InitializeComponent();

        string timeLabel = task.RemindAtUtc.HasValue
            ? task.RemindAtUtc.Value.ToLocalTime().ToString("HH:mm")
            : DateTime.Now.ToString("HH:mm");
        TimeHeaderText.Text = $"Task Reminder • {timeLabel}";
        TitleText.Text = task.Title;

        if (!string.IsNullOrWhiteSpace(task.Notes))
        {
            NotesText.Text = task.Notes;
            NotesText.Visibility = Visibility.Visible;
        }

        MarkDoneBtn.Click += (_, _) =>
        {
            MarkDoneRequested?.Invoke(this, LocalId);
            Close();
        };
        Snooze10Btn.Click += (_, _) =>
        {
            SnoozeRequested?.Invoke(this, (LocalId, TimeSpan.FromMinutes(10)));
            Close();
        };
        Snooze30Btn.Click += (_, _) =>
        {
            SnoozeRequested?.Invoke(this, (LocalId, TimeSpan.FromMinutes(30)));
            Close();
        };
        DismissBtn.Click += (_, _) =>
        {
            DismissRequested?.Invoke(this, LocalId);
            Close();
        };
        CloseBtn.Click += (_, _) =>
        {
            DismissRequested?.Invoke(this, LocalId);
            Close();
        };

        SourceInitialized += (_, _) =>
        {
            Win32Topmost.HideFromAltTab(this);
            PositionBottomRight(stackIndex);
            Win32Topmost.ApplyTopmost(this);
        };
    }

    private void PositionBottomRight(int stackIndex)
    {
        UpdateLayout();
        Rect work = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : 140;
        double offset = stackIndex * (h + 8);
        Left = Math.Max(work.Left, work.Right - w - 16);
        Top = Math.Max(work.Top, work.Bottom - h - 16 - offset);
    }
}
