using System.Text.Json;
using LaunchDeck.Core.GoogleTasks;

namespace LaunchDeck.Core.StickyTasks;

/// <summary>
/// Offline-first store for Sticky Tasks persisted at %LocalAppData%\LaunchDeck\sticky_tasks.json.
/// </summary>
public sealed class StickyTaskStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _sync = new();

    public StickyTaskStore(string? filePath = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LaunchDeck",
                "sticky_tasks.json")
            : filePath;
    }

    public string FilePath { get; }

    public IReadOnlyList<StickyTaskItem> Load()
    {
        lock (_sync)
        {
            return LoadUnsafe();
        }
    }

    public void Save(IReadOnlyList<StickyTaskItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        lock (_sync)
        {
            SaveUnsafe(items);
        }
    }

    public StickyTaskItem AddTask(
        string title,
        string? notes = null,
        DateTimeOffset? remindAtUtc = null,
        string? googleTaskListId = null,
        bool isPinned = false,
        double? pinnedX = null,
        double? pinnedY = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        lock (_sync)
        {
            List<StickyTaskItem> items = LoadUnsafe();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            var item = new StickyTaskItem
            {
                LocalId = Guid.NewGuid().ToString("N"),
                GoogleTaskListId = googleTaskListId,
                Title = title.Trim(),
                Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
                DueDateUtc = remindAtUtc?.ToUniversalTime(),
                RemindAtUtc = remindAtUtc?.ToUniversalTime(),
                ReminderDismissed = false,
                IsPinned = isPinned,
                PinnedX = pinnedX,
                PinnedY = pinnedY,
                UpdatedUtc = now,
                PendingSync = true
            };
            items.Insert(0, item);
            SaveUnsafe(items);
            return item;
        }
    }

    public StickyTaskItem? UpdateTask(
        string localId,
        string? title = null,
        string? notes = null,
        bool clearNotes = false)
    {
        lock (_sync)
        {
            List<StickyTaskItem> items = LoadUnsafe();
            StickyTaskItem? target = FindByLocalId(items, localId);
            if (target is null)
            {
                return null;
            }

            if (title is not null)
            {
                target.Title = title.Trim();
            }
            if (clearNotes)
            {
                target.Notes = null;
            }
            else if (notes is not null)
            {
                target.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            }

            target.UpdatedUtc = DateTimeOffset.UtcNow;
            target.PendingSync = true;
            SaveUnsafe(items);
            return target;
        }
    }

    public StickyTaskItem? SetCompleted(string localId, bool completed)
    {
        lock (_sync)
        {
            List<StickyTaskItem> items = LoadUnsafe();
            StickyTaskItem? target = FindByLocalId(items, localId);
            if (target is null)
            {
                return null;
            }

            target.IsCompleted = completed;
            if (completed)
            {
                target.ReminderDismissed = true;
            }
            target.UpdatedUtc = DateTimeOffset.UtcNow;
            target.PendingSync = true;
            SaveUnsafe(items);
            return target;
        }
    }

    public StickyTaskItem? SetReminder(string localId, DateTimeOffset? remindAtUtc)
    {
        lock (_sync)
        {
            List<StickyTaskItem> items = LoadUnsafe();
            StickyTaskItem? target = FindByLocalId(items, localId);
            if (target is null)
            {
                return null;
            }

            target.RemindAtUtc = remindAtUtc?.ToUniversalTime();
            target.ReminderDismissed = false;
            if (remindAtUtc.HasValue)
            {
                target.DueDateUtc ??= remindAtUtc.Value.ToUniversalTime();
            }
            target.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveUnsafe(items);
            return target;
        }
    }

    public StickyTaskItem? SnoozeReminder(string localId, TimeSpan duration, DateTimeOffset? utcNow = null)
    {
        lock (_sync)
        {
            List<StickyTaskItem> items = LoadUnsafe();
            StickyTaskItem? target = FindByLocalId(items, localId);
            if (target is null)
            {
                return null;
            }

            DateTimeOffset anchor = utcNow ?? DateTimeOffset.UtcNow;
            target.RemindAtUtc = anchor.Add(duration);
            target.ReminderDismissed = false;
            target.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveUnsafe(items);
            return target;
        }
    }

    public StickyTaskItem? SetPinned(
        string localId,
        bool isPinned,
        double? x = null,
        double? y = null,
        double? width = null,
        double? height = null)
    {
        lock (_sync)
        {
            List<StickyTaskItem> items = LoadUnsafe();
            StickyTaskItem? target = FindByLocalId(items, localId);
            if (target is null)
            {
                return null;
            }

            target.IsPinned = isPinned;
            if (x.HasValue)
            {
                target.PinnedX = x.Value;
            }
            if (y.HasValue)
            {
                target.PinnedY = y.Value;
            }
            if (width.HasValue)
            {
                target.PinnedWidth = width.Value;
            }
            if (height.HasValue)
            {
                target.PinnedHeight = height.Value;
            }
            target.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveUnsafe(items);
            return target;
        }
    }

    public bool DeleteTask(string localId)
    {
        lock (_sync)
        {
            List<StickyTaskItem> items = LoadUnsafe();
            int removed = items.RemoveAll(t => string.Equals(t.LocalId, localId, StringComparison.Ordinal));
            if (removed == 0)
            {
                return false;
            }
            SaveUnsafe(items);
            return true;
        }
    }

    /// <summary>
    /// Merges remote tasks from a Google Task list into the local store while preserving
    /// local-only reminder timestamps, pinned state/coordinates, and unsynced pending edits.
    /// </summary>
    public IReadOnlyList<StickyTaskItem> MergeRemoteTasks(
        string taskListId,
        IReadOnlyList<GoogleTaskDto> remoteTasks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskListId);
        ArgumentNullException.ThrowIfNull(remoteTasks);

        lock (_sync)
        {
            List<StickyTaskItem> items = LoadUnsafe();
            var localByGoogleId = new Dictionary<string, StickyTaskItem>(StringComparer.Ordinal);
            foreach (StickyTaskItem item in items)
            {
                if (!string.IsNullOrEmpty(item.GoogleTaskId))
                {
                    localByGoogleId[item.GoogleTaskId] = item;
                }
            }

            var activeRemoteIds = new HashSet<string>(StringComparer.Ordinal);

            foreach (GoogleTaskDto remote in remoteTasks)
            {
                if (remote.Deleted)
                {
                    if (localByGoogleId.TryGetValue(remote.Id, out StickyTaskItem? deletedLocal) && !deletedLocal.PendingSync)
                    {
                        items.Remove(deletedLocal);
                    }
                    continue;
                }

                activeRemoteIds.Add(remote.Id);

                if (localByGoogleId.TryGetValue(remote.Id, out StickyTaskItem? existing))
                {
                    bool remoteIsNewer = remote.UpdatedUtc.HasValue && remote.UpdatedUtc.Value > existing.UpdatedUtc;
                    if (!existing.PendingSync || remoteIsNewer)
                    {
                        existing.GoogleTaskListId = taskListId;
                        existing.Title = remote.Title;
                        existing.Notes = remote.Notes;
                        existing.IsCompleted = remote.IsCompleted;
                        existing.DueDateUtc = remote.DueUtc;
                        existing.UpdatedUtc = remote.UpdatedUtc ?? DateTimeOffset.UtcNow;
                        existing.PendingSync = false;
                    }
                }
                else
                {
                    var added = new StickyTaskItem
                    {
                        LocalId = Guid.NewGuid().ToString("N"),
                        GoogleTaskId = remote.Id,
                        GoogleTaskListId = taskListId,
                        Title = remote.Title,
                        Notes = remote.Notes,
                        IsCompleted = remote.IsCompleted,
                        DueDateUtc = remote.DueUtc,
                        UpdatedUtc = remote.UpdatedUtc ?? DateTimeOffset.UtcNow,
                        PendingSync = false
                    };
                    items.Add(added);
                }
            }

            items.RemoveAll(item =>
                string.Equals(item.GoogleTaskListId, taskListId, StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(item.GoogleTaskId) &&
                !item.PendingSync &&
                !activeRemoteIds.Contains(item.GoogleTaskId!));

            SaveUnsafe(items);
            return items;
        }
    }

    private static StickyTaskItem? FindByLocalId(List<StickyTaskItem> items, string localId) =>
        items.FirstOrDefault(t => string.Equals(t.LocalId, localId, StringComparison.Ordinal));

    private List<StickyTaskItem> LoadUnsafe()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return [];
            }

            string json = File.ReadAllText(FilePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return [];
            }

            return JsonSerializer.Deserialize<List<StickyTaskItem>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private void SaveUnsafe(IReadOnlyList<StickyTaskItem> items)
    {
        string? dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(items, JsonOptions);
        string tmp = $"{FilePath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, FilePath, overwrite: true);
    }
}
