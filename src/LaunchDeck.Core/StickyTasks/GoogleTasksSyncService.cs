using LaunchDeck.Core.GoogleTasks;
using LaunchDeck.Core.System;

namespace LaunchDeck.Core.StickyTasks;

/// <summary>
/// Coordinates offline-first StickyTaskStore operations with Google Tasks REST API synchronization.
/// </summary>
public sealed class GoogleTasksSyncService : IDisposable
{
    private readonly SecureTokenStore _tokenStore;
    private readonly GoogleOAuthService _oauthService;
    private readonly StickyTaskStore _taskStore;
    private readonly AppSettings _settings;
    private readonly GoogleTasksClient _tasksClient;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public GoogleTasksSyncService(
        SecureTokenStore tokenStore,
        GoogleOAuthService oauthService,
        StickyTaskStore taskStore,
        AppSettings settings,
        GoogleTasksClient? tasksClient = null)
    {
        _tokenStore = tokenStore ?? throw new ArgumentNullException(nameof(tokenStore));
        _oauthService = oauthService ?? throw new ArgumentNullException(nameof(oauthService));
        _taskStore = taskStore ?? throw new ArgumentNullException(nameof(taskStore));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _tasksClient = tasksClient ?? new GoogleTasksClient(_oauthService.GetValidAccessTokenAsync);
    }

    public bool IsSignedIn => _tokenStore.LoadToken() is not null;
    public string? SignedInEmail => _tokenStore.LoadToken()?.Email;
    public bool HasClientConfig => _tokenStore.LoadClientConfig() is not null;
    public DateTimeOffset? LastSyncUtc { get; private set; }
    public string? LastError { get; private set; }

    public async Task<IReadOnlyList<GoogleTaskList>> GetTaskListsAsync(CancellationToken ct = default)
    {
        if (!IsSignedIn)
        {
            return [];
        }

        return await _tasksClient.GetTaskListsAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StickyTaskItem>> SyncAsync(string? taskListId = null, CancellationToken ct = default)
    {
        if (!IsSignedIn)
        {
            return _taskStore.Load();
        }

        await _syncLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string? resolvedListId = await ResolveTaskListIdAsync(taskListId, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(resolvedListId))
            {
                LastError = "No Google Task list found.";
                return _taskStore.Load();
            }

            IReadOnlyList<StickyTaskItem> snapshot = _taskStore.Load();
            List<StickyTaskItem> mutable = snapshot.ToList();
            bool pushedAny = false;

            foreach (StickyTaskItem item in mutable)
            {
                if (!item.PendingSync)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(item.GoogleTaskId))
                {
                    string targetList = string.IsNullOrWhiteSpace(item.GoogleTaskListId)
                        ? resolvedListId
                        : item.GoogleTaskListId;

                    GoogleTaskDto created = await _tasksClient.CreateTaskAsync(
                        targetList,
                        item.Title,
                        item.Notes,
                        item.DueDateUtc ?? item.RemindAtUtc,
                        ct).ConfigureAwait(false);

                    item.GoogleTaskId = created.Id;
                    item.GoogleTaskListId = targetList;

                    if (item.IsCompleted)
                    {
                        await _tasksClient.SetCompletedAsync(targetList, created.Id, true, ct).ConfigureAwait(false);
                    }

                    item.PendingSync = false;
                    item.UpdatedUtc = DateTimeOffset.UtcNow;
                    pushedAny = true;
                }
                else
                {
                    string targetList = string.IsNullOrWhiteSpace(item.GoogleTaskListId)
                        ? resolvedListId
                        : item.GoogleTaskListId;

                    await _tasksClient.UpdateTaskAsync(
                        targetList,
                        item.GoogleTaskId,
                        item.Title,
                        item.Notes ?? string.Empty,
                        item.DueDateUtc ?? item.RemindAtUtc,
                        clearDue: !(item.DueDateUtc ?? item.RemindAtUtc).HasValue,
                        ct).ConfigureAwait(false);

                    await _tasksClient.SetCompletedAsync(
                        targetList,
                        item.GoogleTaskId,
                        item.IsCompleted,
                        ct).ConfigureAwait(false);

                    item.PendingSync = false;
                    item.UpdatedUtc = DateTimeOffset.UtcNow;
                    pushedAny = true;
                }
            }

            if (pushedAny)
            {
                _taskStore.Save(mutable);
            }

            IReadOnlyList<GoogleTaskDto> remoteTasks = await _tasksClient
                .GetTasksAsync(resolvedListId, showCompleted: true, showHidden: true, ct)
                .ConfigureAwait(false);

            IReadOnlyList<StickyTaskItem> merged = _taskStore.MergeRemoteTasks(resolvedListId, remoteTasks);
            LastSyncUtc = DateTimeOffset.UtcNow;
            LastError = null;
            return merged;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastError = ex.Message;
            return _taskStore.Load();
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<StickyTaskItem> AddTaskAsync(
        string title,
        string? notes = null,
        DateTimeOffset? remindAtUtc = null,
        string? taskListId = null,
        CancellationToken ct = default)
    {
        string? targetList = taskListId ?? _settings.GoogleDefaultTaskListId;
        StickyTaskItem local = _taskStore.AddTask(title, notes, remindAtUtc, targetList);

        if (!IsSignedIn)
        {
            return local;
        }

        try
        {
            string? resolved = await ResolveTaskListIdAsync(targetList, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                GoogleTaskDto created = await _tasksClient.CreateTaskAsync(
                    resolved,
                    local.Title,
                    local.Notes,
                    local.DueDateUtc ?? local.RemindAtUtc,
                    ct).ConfigureAwait(false);

                List<StickyTaskItem> items = _taskStore.Load().ToList();
                StickyTaskItem? match = items.FirstOrDefault(t => t.LocalId == local.LocalId);
                if (match is not null)
                {
                    match.GoogleTaskId = created.Id;
                    match.GoogleTaskListId = resolved;
                    match.PendingSync = false;
                    match.UpdatedUtc = created.UpdatedUtc ?? DateTimeOffset.UtcNow;
                    _taskStore.Save(items);
                    local = match;
                }
            }
            LastError = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastError = ex.Message;
        }

        return local;
    }

    public async Task<StickyTaskItem?> SetCompletedAsync(
        string localId,
        bool completed,
        CancellationToken ct = default)
    {
        StickyTaskItem? local = _taskStore.SetCompleted(localId, completed);
        if (local is null || !IsSignedIn || string.IsNullOrWhiteSpace(local.GoogleTaskId))
        {
            return local;
        }

        try
        {
            string? listId = await ResolveTaskListIdAsync(local.GoogleTaskListId, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(listId))
            {
                await _tasksClient.SetCompletedAsync(listId, local.GoogleTaskId, completed, ct).ConfigureAwait(false);
                List<StickyTaskItem> items = _taskStore.Load().ToList();
                StickyTaskItem? match = items.FirstOrDefault(t => t.LocalId == localId);
                if (match is not null)
                {
                    match.PendingSync = false;
                    _taskStore.Save(items);
                    local = match;
                }
            }
            LastError = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastError = ex.Message;
        }

        return local;
    }

    public async Task<bool> DeleteTaskAsync(string localId, CancellationToken ct = default)
    {
        StickyTaskItem? snapshot = _taskStore.Load().FirstOrDefault(t => t.LocalId == localId);
        bool deleted = _taskStore.DeleteTask(localId);
        if (!deleted)
        {
            return false;
        }

        if (!IsSignedIn || snapshot is null || string.IsNullOrWhiteSpace(snapshot.GoogleTaskId))
        {
            return true;
        }

        try
        {
            string? listId = await ResolveTaskListIdAsync(snapshot.GoogleTaskListId, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(listId))
            {
                await _tasksClient.DeleteTaskAsync(listId, snapshot.GoogleTaskId, ct).ConfigureAwait(false);
            }
            LastError = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastError = ex.Message;
        }

        return true;
    }

    private async Task<string?> ResolveTaskListIdAsync(string? preferredListId, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(preferredListId))
        {
            return preferredListId;
        }

        if (!string.IsNullOrWhiteSpace(_settings.GoogleDefaultTaskListId))
        {
            return _settings.GoogleDefaultTaskListId;
        }

        IReadOnlyList<GoogleTaskList> lists = await _tasksClient.GetTaskListsAsync(ct).ConfigureAwait(false);
        GoogleTaskList? first = lists.FirstOrDefault();
        if (first is not null)
        {
            _settings.GoogleDefaultTaskListId = first.Id;
            _settings.GoogleDefaultTaskListTitle = first.Title;
            try
            {
                AppSettingsStore.Save(_settings);
            }
            catch
            {
                // Ignore non-fatal settings write errors.
            }
            return first.Id;
        }

        return null;
    }

    public void Dispose()
    {
        _syncLock.Dispose();
        _tasksClient.Dispose();
    }
}
