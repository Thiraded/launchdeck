using System.IO;
using System.Windows;
using System.Windows.Input;
using LaunchDeck.Core.Models;
using LaunchDeck.Core.Network;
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
        _portScanner = new PortScanner();
        _portKiller = new PortKiller();
        _supervisor = new TaskSupervisor(_repoRoot);
        _coordinator = new FlowCoordinator();

        _launcher = new FloatingLauncherWindow(_coordinator);
        _speedDial = new SpeedDialWindow(_coordinator, _launcher);
        _speedDial.ExitRequested += (_, _) => Shutdown(0);

        _coordinator.PanelOpenRequested += (_, tool) => ShowToolPanel(tool);
        _coordinator.PanelCloseRequested += (_, tool) => HideToolPanel(tool);

        _hotkeyService = new GlobalHotkeyService();
        _hotkeyService.HotkeyPressed += (_, _) => Dispatcher.Invoke(() => _coordinator.ToggleLauncher());
        _hotkeyService.Start();

        _launcher.Show();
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

        DeckPanelWindow panel = tool switch
        {
            DeckToolId.WorksDashboard => new WorksDashboardPanel(ManifestPath, _supervisor!, OpenLogsForWork, _coordinator),
            DeckToolId.LocalhostManager => new LocalhostManagerPanel(_portScanner!, _portKiller!),
            DeckToolId.AwayNote => new AwayNotePanel(),
            DeckToolId.QuickJump => new QuickJumpPanel(_repoRoot, LoadManifest),
            DeckToolId.LogViewer => GetOrCreateLogViewer(),
            _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, null)
        };

        WirePanelEvents(tool, panel);
        _panels[tool] = panel;
        return panel;
    }

    private LogViewerPanel GetOrCreateLogViewer()
    {
        if (_logViewer is null)
        {
            _logViewer = new LogViewerPanel(_supervisor!);
            WirePanelEvents(DeckToolId.LogViewer, _logViewer);
        }
        return _logViewer;
    }

    private void WirePanelEvents(DeckToolId tool, DeckPanelWindow panel)
    {
        panel.SourceInitialized += (_, _) => _coordinator?.RegisterHwnd(Win32Topmost.GetWindowHandle(panel));
        panel.Closed += (_, _) => _coordinator?.UnregisterHwnd(Win32Topmost.GetWindowHandle(panel));
        panel.CloseRequested += (_, _) => _coordinator?.NotifyPanelClosedByUser(tool);
        panel.Deactivated += (_, _) => _speedDial?.ScheduleFocusCheck();
        panel.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                _coordinator?.HandleEscape();
                args.Handled = true;
            }
        };
    }

    private void ShowToolPanel(DeckToolId tool)
    {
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
        _hotkeyService?.Dispose();
        _supervisor?.Dispose();
        _instanceGuard?.Dispose();
        base.OnExit(e);
    }
}
