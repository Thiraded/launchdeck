using LaunchDeck.Core.StickyTasks;
using LaunchDeck.UI.Panels;

namespace LaunchDeck.UI.Services;

/// <summary>
/// Manages draggable, always-on-top PinnedNoteWindow instances with live countdowns.
/// </summary>
public sealed class PinnedNoteManager
{
    private readonly StickyTaskStore _store;
    private readonly GoogleTasksSyncService _syncService;
    private readonly Dictionary<string, PinnedNoteWindow> _windows = new(StringComparer.Ordinal);

    public event EventHandler? TasksChanged;

    public PinnedNoteManager(StickyTaskStore store, GoogleTasksSyncService syncService)
    {
        _store = store;
        _syncService = syncService;
    }

    public void SyncWithStore()
    {
        IReadOnlyList<StickyTaskItem> all = _store.Load();
        var activePinned = all
            .Where(t => t.IsPinned && !t.IsCompleted)
            .ToDictionary(t => t.LocalId, StringComparer.Ordinal);

        List<string> toClose = _windows.Keys
            .Where(id => !activePinned.ContainsKey(id))
            .ToList();

        foreach (string id in toClose)
        {
            if (_windows.Remove(id, out PinnedNoteWindow? win))
            {
                win.Close();
            }
        }

        int offsetIdx = 0;
        foreach (StickyTaskItem item in activePinned.Values)
        {
            if (_windows.TryGetValue(item.LocalId, out PinnedNoteWindow? existing))
            {
                existing.UpdateTask(item);
                if (!existing.IsVisible)
                {
                    existing.Show();
                }
            }
            else
            {
                if (!item.PinnedX.HasValue || !item.PinnedY.HasValue)
                {
                    item.PinnedX = System.Windows.SystemParameters.WorkArea.Right - 294 - (offsetIdx * 18);
                    item.PinnedY = System.Windows.SystemParameters.WorkArea.Top + 56 + (offsetIdx * 28);
                    _store.SetPinned(item.LocalId, true, item.PinnedX, item.PinnedY);
                }

                var win = new PinnedNoteWindow(item);
                win.BoundsSaved += (_, bounds) =>
                    _store.SetPinned(bounds.LocalId, true, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
                win.DoneRequested += async (_, id) =>
                {
                    await _syncService.SetCompletedAsync(id, true);
                    SyncWithStore();
                    TasksChanged?.Invoke(this, EventArgs.Empty);
                };
                win.UnpinRequested += (_, id) =>
                {
                    _store.SetPinned(id, false);
                    SyncWithStore();
                    TasksChanged?.Invoke(this, EventArgs.Empty);
                };

                _windows[item.LocalId] = win;
                win.Show();
                offsetIdx++;
            }
        }
    }

    public void CloseAll()
    {
        foreach (PinnedNoteWindow win in _windows.Values.ToList())
        {
            try
            {
                win.Close();
            }
            catch
            {
                // Ignore close errors during shutdown.
            }
        }
        _windows.Clear();
    }
}
