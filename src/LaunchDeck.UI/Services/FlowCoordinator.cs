using LaunchDeck.Core.Models;

namespace LaunchDeck.UI.Services;

/// <summary>
/// Coordinates the Floating Launcher FAB, Speed Dial rail, and active DeckPanelWindow instances
/// so opening or switching panels preserves continuous navigation without collapsing the rail.
/// </summary>
public sealed class FlowCoordinator
{
    private readonly HashSet<nint> _ownedHwnds = [];
    private int _modalDepth;

    public bool IsRailOpen { get; private set; }
    public DeckToolId? ActiveTool { get; private set; }

    public event EventHandler? StateChanged;
    public event EventHandler<bool>? RailVisibilityChanged;
    public event EventHandler<DeckToolId>? PanelOpenRequested;
    public event EventHandler<DeckToolId>? PanelCloseRequested;

    public void RegisterHwnd(nint hwnd)
    {
        if (hwnd != nint.Zero)
        {
            _ownedHwnds.Add(hwnd);
        }
    }

    public void UnregisterHwnd(nint hwnd)
    {
        _ownedHwnds.Remove(hwnd);
    }

    public bool IsOwnedHwnd(nint hwnd) => hwnd != nint.Zero && _ownedHwnds.Contains(hwnd);

    public void ToggleLauncher()
    {
        if (IsRailOpen)
        {
            CollapseAll();
        }
        else
        {
            OpenRail();
        }
    }

    public void OpenRail()
    {
        if (IsRailOpen)
        {
            return;
        }
        IsRailOpen = true;
        RailVisibilityChanged?.Invoke(this, true);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Opens or switches to the selected tool while keeping the Speed Dial rail open.
    /// Clicking the already-active tool toggles that panel closed without collapsing the rail.
    /// </summary>
    public void SelectTool(DeckToolId tool)
    {
        if (!IsRailOpen)
        {
            IsRailOpen = true;
            RailVisibilityChanged?.Invoke(this, true);
        }

        if (ActiveTool == tool)
        {
            DeckToolId closing = tool;
            ActiveTool = null;
            PanelCloseRequested?.Invoke(this, closing);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (ActiveTool is DeckToolId previous)
        {
            ActiveTool = null;
            PanelCloseRequested?.Invoke(this, previous);
        }

        ActiveTool = tool;
        PanelOpenRequested?.Invoke(this, tool);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void NotifyPanelClosedByUser(DeckToolId tool)
    {
        if (ActiveTool == tool)
        {
            ActiveTool = null;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void HandleEscape()
    {
        if (ActiveTool is DeckToolId active)
        {
            ActiveTool = null;
            PanelCloseRequested?.Invoke(this, active);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (IsRailOpen)
        {
            CollapseAll();
        }
    }

    public void BeginModalOperation() => _modalDepth++;

    public void EndModalOperation()
    {
        if (_modalDepth > 0)
        {
            _modalDepth--;
        }
    }

    public void HandleExternalFocusCheck(nint foregroundHwnd)
    {
        if (_modalDepth > 0 || (!IsRailOpen && ActiveTool is null))
        {
            return;
        }

        if (foregroundHwnd != nint.Zero && !IsOwnedHwnd(foregroundHwnd))
        {
            CollapseAll();
        }
    }

    public void CollapseAll()
    {
        bool changed = IsRailOpen || ActiveTool is not null;
        if (ActiveTool is DeckToolId active)
        {
            ActiveTool = null;
            PanelCloseRequested?.Invoke(this, active);
        }

        if (IsRailOpen)
        {
            IsRailOpen = false;
            RailVisibilityChanged?.Invoke(this, false);
        }

        if (changed)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
