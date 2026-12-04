namespace LaunchDeck.Core.StickyTasks;

/// <summary>
/// Represents a sticky note/task stored locally and optionally synchronized with Google Tasks.
/// Exact reminder times and pinned window coordinates are preserved locally.
/// </summary>
public sealed class StickyTaskItem
{
    public string LocalId { get; set; } = Guid.NewGuid().ToString("N");
    public string? GoogleTaskId { get; set; }
    public string? GoogleTaskListId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public bool IsCompleted { get; set; }
    public DateTimeOffset? DueDateUtc { get; set; }
    public DateTimeOffset? RemindAtUtc { get; set; }
    public bool ReminderDismissed { get; set; }
    public bool IsPinned { get; set; }
    public double? PinnedX { get; set; }
    public double? PinnedY { get; set; }
    public double? PinnedWidth { get; set; }
    public double? PinnedHeight { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool PendingSync { get; set; }
}
