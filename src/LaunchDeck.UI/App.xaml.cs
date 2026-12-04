using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using LaunchDeck.Core.GoogleTasks;
using LaunchDeck.Core.Models;
using LaunchDeck.Core.Network;
using LaunchDeck.Core.StickyTasks;
using LaunchDeck.Core.System;
using LaunchDeck.Core.Tasks;
using LaunchDeck.UI.Controls;
using LaunchDeck.UI.Interop;
using LaunchDeck.UI.Panels;
using LaunchDeck.UI.Services;

namespace LaunchDeck.UI;

public partial class App : Application
{
    private SingleInstanceGuard? _instanceGuard;
    private GlobalHotkeyService? _hotkeyService;
    private TaskSupervisor? _supervisor;
    private PortScanner? _portScanner;
    private PortKiller? _portKiller;
    private FlowCoordinator? _coordinator;
    private FloatingLauncherWindow? _launcher;
    private SpeedDialWindow? _speedDial;
    private AppSettings _settings = new();
    private GitHubReleaseUpdater? _updater;
    private StartupRegistrationService? _startupService;
    private DesktopShortcutService? _shortcutService;
    private SecureTokenStore? _tokenStore;
    private GoogleOAuthService? _oauthService;
    private StickyTaskStore? _stickyStore;
    private GoogleTasksSyncService? _stickySyncService;
    private PinnedNoteManager? _pinnedNoteManager;
    private DispatcherTimer? _reminderTimer;
    private DispatcherTimer? _autoSyncTimer;
    private readonly Dictionary<string, ReminderToastWindow> _openReminderToasts = new(StringComparer.Ordinal);
    private UpdateCheckResult? _startupUpdateResult;
    private readonly Dictionary<DeckToolId, DeckPanelWindow> _panels = [];
    private LogViewerPanel? _logViewer;
    private string _repoRoot = Directory.GetCurrentDirectory();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceGuard = new SingleInstanceGuard();
        if (!_instanceGuard.IsPrimaryInstance)
        {
            Shutdown(0);
            return;
        }

        _repoRoot = ResolveRepoRoot();
        _settings = AppSettingsStore.Load();
        _portScanner = new PortScanner();
        _portKiller = new PortKiller();
        _supervisor = new TaskSupervisor(_repoRoot);
        _updater = new GitHubReleaseUpdater();
        _startupService = new StartupRegistrationService();
        _shortcutService = new DesktopShortcutService();
        _tokenStore = new SecureTokenStore();
        _oauthService = new GoogleOAuthService(_tokenStore);
        _stickyStore = new StickyTaskStore();
        _stickySyncService = new GoogleTasksSyncService(_tokenStore, _oauthService, _stickyStore, _settings);
        _pinnedNoteManager = new PinnedNoteManager(_stickyStore, _stickySyncService);
        _pinnedNoteManager.TasksChanged += (_, _) => RefreshStickyTasksPanelIfOpen();
        _coordinator = new FlowCoordinator();

        _launcher = new FloatingLauncherWindow(_coordinator);
        _speedDial = new SpeedDialWindow(_coordinator, _launcher);
        _speedDial.ExitRequested += (_, _) => Shutdown(0);

        _coordinator.RailVisibilityChanged += (_, open) =>
        {
            if (!open)
            {
                HideLogViewer();
            }
        };
        _coordinator.PanelOpenRequested += (_, tool) => ShowToolPanel(tool);
        _coordinator.PanelCloseRequested += (_, tool) => HideToolPanel(tool);

        _hotkeyService = new GlobalHotkeyService();
        _hotkeyService.HotkeyPressed += (_, _) => Dispatcher.Invoke(() => _coordinator.ToggleLauncher());
        ApplyHotkeyPreset(_settings.HotkeyPreset);

        _launcher.Show();
        _pinnedNoteManager.SyncWithStore();
        StartReminderAndSyncTimers();

        if (_settings.CheckUpdatesOnStartup)
        {
            _ = CheckUpdatesOnStartupAsync();
        }
    }

    private string ManifestPath => Path.Combine(_repoRoot, "works.json");

    private TaskManifest LoadManifest() =>
        TaskManifest.Load(ManifestPath);

    private DeckPanelWindow GetOrCreatePanel(DeckToolId tool)
    {
        if (_panels.TryGetValue(tool, out var existing))
        {
            return existing;
        }

        if (tool == DeckToolId.LogViewer)
        {
            return GetOrCreateLogViewer();
        }

        DeckPanelWindow panel = tool switch
        {
            DeckToolId.WorksDashboard => new WorksDashboardPanel(ManifestPath, _supervisor!, OpenLogsForWork, _coordinator),
            DeckToolId.LocalhostManager => new LocalhostManagerPanel(_portScanner!, _portKiller!),
            DeckToolId.AwayNote => new AwayNotePanel(),
            DeckToolId.StickyTasks => new StickyTasksPanel(_stickyStore!, _stickySyncService!, _pinnedNoteManager!, _settings, ShowReminderToast),
            DeckToolId.QuickJump => new QuickJumpPanel(_repoRoot, LoadManifest),
            DeckToolId.Settings => CreateSettingsPanel(),
            _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, null)
        };

        WirePanelEvents(tool, panel);
        _panels[tool] = panel;
        return panel;
    }

    private SettingsPanel CreateSettingsPanel()
    {
        var panel = new SettingsPanel(
            _updater!,
            _startupService!,
            _shortcutService!,
            _settings,
            ManifestPath,
            ApplyHotkeyPreset,
            () => _launcher?.ResetToDefaultPosition(),
            available => _speedDial?.SetUpdateAvailableBadge(available),
            () => Shutdown(0),
            _tokenStore!,
            _oauthService!,
            _stickySyncService!,
            _coordinator,
            OnGoogleSettingsChanged);

        if (_startupUpdateResult is not null)
        {
            panel.ApplyBackgroundCheckResult(_startupUpdateResult);
        }

        return panel;
    }

    private void OnGoogleSettingsChanged()
    {
        ConfigureAutoSyncTimer();
        _pinnedNoteManager?.SyncWithStore();
        RefreshStickyTasksPanelIfOpen();
    }

    private void RefreshStickyTasksPanelIfOpen()
    {
        if (_panels.TryGetValue(DeckToolId.StickyTasks, out DeckPanelWindow? panel) && panel is StickyTasksPanel stp)
        {
            stp.RefreshFromExternalChange();
        }
    }

    private void StartReminderAndSyncTimers()
    {
        _reminderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _reminderTimer.Tick += (_, _) => CheckDueReminders();
        _reminderTimer.Start();

        _autoSyncTimer = new DispatcherTimer();
        _autoSyncTimer.Tick += async (_, _) => await RunBackgroundSyncAsync();
        ConfigureAutoSyncTimer();
    }

    private void ConfigureAutoSyncTimer()
    {
        if (_autoSyncTimer is null)
        {
            return;
        }

        _autoSyncTimer.Stop();
        if (_settings.GoogleAutoSyncMinutes > 0)
        {
            _autoSyncTimer.Interval = TimeSpan.FromMinutes(_settings.GoogleAutoSyncMinutes);
            _autoSyncTimer.Start();
        }
    }

    private async Task RunBackgroundSyncAsync()
    {
        if (_stickySyncService is null || !_stickySyncService.IsSignedIn)
        {
            return;
        }

        await _stickySyncService.SyncAsync();
        _pinnedNoteManager?.SyncWithStore();
        RefreshStickyTasksPanelIfOpen();
    }

    private void CheckDueReminders()
    {
        if (_stickyStore is null)
        {
            return;
        }

        IReadOnlyList<StickyTaskItem> due = ReminderScheduler.GetDueReminders(_stickyStore.Load(), DateTimeOffset.UtcNow);
        foreach (StickyTaskItem task in due)
        {
            if (!_openReminderToasts.ContainsKey(task.LocalId))
            {
                ShowReminderToast(task);
            }
        }
    }

    private void ShowReminderToast(StickyTaskItem task)
    {
        if (_openReminderToasts.TryGetValue(task.LocalId, out ReminderToastWindow? existing))
        {
            existing.Activate();
            return;
        }

        int stackIdx = _openReminderToasts.Count;
        var toast = new ReminderToastWindow(task, stackIdx);
        _openReminderToasts[task.LocalId] = toast;

        toast.MarkDoneRequested += async (_, id) =>
        {
            if (_stickySyncService is not null)
            {
                await _stickySyncService.SetCompletedAsync(id, true);
            }
            _pinnedNoteManager?.SyncWithStore();
            RefreshStickyTasksPanelIfOpen();
        };

        toast.SnoozeRequested += (_, args) =>
        {
            _stickyStore?.SnoozeReminder(args.LocalId, args.Duration);
            _pinnedNoteManager?.SyncWithStore();
            RefreshStickyTasksPanelIfOpen();
        };

        toast.DismissRequested += (_, id) =>
        {
            if (_stickyStore is not null)
            {
                List<StickyTaskItem> items = _stickyStore.Load().ToList();
                StickyTaskItem? match = items.FirstOrDefault(t => t.LocalId == id);
                if (match is not null)
                {
                    match.ReminderDismissed = true;
                    match.UpdatedUtc = DateTimeOffset.UtcNow;
                    _stickyStore.Save(items);
                }
            }
            RefreshStickyTasksPanelIfOpen();
        };

        toast.Closed += (_, _) => _openReminderToasts.Remove(task.LocalId);

        if (_settings.ReminderSoundEnabled)
        {
            try
            {
                SystemSounds.Exclamation.Play();
            }
            catch
            {
                // Ignore audio playback errors.
            }
        }

        toast.Show();
    }

    private (bool Success, string Message) ApplyHotkeyPreset(string preset)
    {
        if (_hotkeyService is null)
        {
            return (false, "Hotkey service not initialized.");
        }

        if (!AppSettingsStore.TryParseHotkeyPreset(preset, out uint modifiers, out uint vk))
        {
            _hotkeyService.Stop();
            return (true, "Global hotkey disabled.");
        }

        if (_hotkeyService.Start(modifiers, vk))
        {
            return (true, $"Active hotkey: {preset}");
        }

        return (false, _hotkeyService.LastError ?? $"Could not register {preset}");
    }

    private async Task CheckUpdatesOnStartupAsync()
    {
        if (_updater is null)
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            UpdateCheckResult result = await _updater.CheckForUpdatesAsync(SettingsPanel.GetCurrentVersion());
            _startupUpdateResult = result;

            await Dispatcher.InvokeAsync(() =>
            {
                _speedDial?.SetUpdateAvailableBadge(result.IsUpdateAvailable);
                if (_panels.TryGetValue(DeckToolId.Settings, out var existing) && existing is SettingsPanel sp)
                {
                    sp.ApplyBackgroundCheckResult(result);
                }
            });
        }
        catch
        {
            // Startup update check is best-effort and never blocks or crashes launch.
        }
    }

    private LogViewerPanel GetOrCreateLogViewer()
    {
        if (_logViewer is null)
        {
            _logViewer = new LogViewerPanel(_supervisor!);
            WirePanelEvents(DeckToolId.LogViewer, _logViewer);
            _panels[DeckToolId.LogViewer] = _logViewer;
        }
        return _logViewer;
    }

    private void WirePanelEvents(DeckToolId tool, DeckPanelWindow panel)
    {
        panel.SourceInitialized += (_, _) => _coordinator?.RegisterHwnd(Win32Topmost.GetWindowHandle(panel));
        panel.Closed += (_, _) => _coordinator?.UnregisterHwnd(Win32Topmost.GetWindowHandle(panel));
        panel.CloseRequested += (_, _) => _coordinator?.NotifyPanelClosedByUser(tool);
        panel.Deactivated += (_, _) =>
        {
            if (panel == _logViewer && _logViewer.IsVisible && _coordinator is { IsRailOpen: false, ActiveTool: null })
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_logViewer.IsVisible && !_coordinator.IsOwnedHwnd(Win32Topmost.GetForegroundWindowHandle()))
                    {
                        _logViewer.HideAnimated();
                    }
                });
                return;
            }
            _speedDial?.ScheduleFocusCheck();
        };
        panel.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                if (panel == _logViewer && _logViewer.IsVisible)
                {
                    _logViewer.HideAnimated();
                    args.Handled = true;
                    return;
                }
                _coordinator?.HandleEscape();
                args.Handled = true;
            }
        };
    }

    private void ShowToolPanel(DeckToolId tool)
    {
        if (tool != DeckToolId.LogViewer)
        {
            HideLogViewer();
        }
        DeckPanelWindow panel = GetOrCreatePanel(tool);
        Rect anchor = _speedDial?.GetCombinedAnchorBounds() ?? _launcher!.GetAnchorBounds();
        panel.PositionNear(anchor);
        panel.ShowAnimated();
        panel.Activate();
    }

    private void HideToolPanel(DeckToolId tool)
    {
        if (_panels.TryGetValue(tool, out var panel))
        {
            panel.HideAnimated();
        }
        if (tool == DeckToolId.WorksDashboard)
        {
            HideLogViewer();
        }
    }

    private void HideLogViewer()
    {
        if (_logViewer is { IsVisible: true })
        {
            _logViewer.HideAnimated();
        }
    }

    private void OpenLogsForWork(WorkItem work)
    {
        LogViewerPanel viewer = GetOrCreateLogViewer();
        viewer.AttachWork(work);
        Rect anchor = _speedDial?.GetCombinedAnchorBounds() ?? _launcher!.GetAnchorBounds();
        viewer.PositionNear(anchor);
        viewer.ShowAnimated();
        viewer.Activate();
    }

    private static string ResolveRepoRoot()
    {
        string? cur = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(cur); i++)
        {
            if (File.Exists(Path.Combine(cur, "works.json")))
            {
                return cur;
            }
            cur = Directory.GetParent(cur)?.FullName;
        }
        return Directory.GetCurrentDirectory();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _reminderTimer?.Stop();
        _autoSyncTimer?.Stop();
        _pinnedNoteManager?.CloseAll();
        foreach (ReminderToastWindow toast in _openReminderToasts.Values.ToList())
        {
            try
            {
                toast.Close();
            }
            catch
            {
                // Ignore close errors on exit.
            }
        }
        _openReminderToasts.Clear();

        _stickySyncService?.Dispose();
        _oauthService?.Dispose();
        _updater?.Dispose();
        _hotkeyService?.Dispose();
        _supervisor?.Dispose();
        _instanceGuard?.Dispose();
        base.OnExit(e);
    }
}
