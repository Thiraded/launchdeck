using LaunchDeck.Core.Models;
using LaunchDeck.UI.Services;

namespace LaunchDeck.Tests;

public sealed class FlowCoordinatorTests
{
    [Fact]
    public void SelectTool_KeepsSpeedDialRailOpen_ForContinuousNavigation()
    {
        var coordinator = new FlowCoordinator();
        var opened = new List<DeckToolId>();
        var closed = new List<DeckToolId>();
        coordinator.PanelOpenRequested += (_, id) => opened.Add(id);
        coordinator.PanelCloseRequested += (_, id) => closed.Add(id);

        coordinator.ToggleLauncher();
        Assert.True(coordinator.IsRailOpen);
        Assert.Null(coordinator.ActiveTool);

        // Opening Works Dashboard MUST NOT collapse Speed Dial.
        coordinator.SelectTool(DeckToolId.WorksDashboard);
        Assert.True(coordinator.IsRailOpen);
        Assert.Equal(DeckToolId.WorksDashboard, coordinator.ActiveTool);
        Assert.Equal([DeckToolId.WorksDashboard], opened);
        Assert.Empty(closed);

        // Switching directly to Localhost Manager swaps active panel while keeping rail open.
        coordinator.SelectTool(DeckToolId.LocalhostManager);
        Assert.True(coordinator.IsRailOpen);
        Assert.Equal(DeckToolId.LocalhostManager, coordinator.ActiveTool);
        Assert.Equal([DeckToolId.WorksDashboard], closed);
        Assert.Equal([DeckToolId.WorksDashboard, DeckToolId.LocalhostManager], opened);

        // Clicking active tool again closes panel only, keeping rail open.
        coordinator.SelectTool(DeckToolId.LocalhostManager);
        Assert.True(coordinator.IsRailOpen);
        Assert.Null(coordinator.ActiveTool);
    }

    [Fact]
    public void ExternalFocusCheck_IgnoresOwnedHwnds_AndCollapsesOnExternalWindow()
    {
        var coordinator = new FlowCoordinator();
        nint fabHwnd = 1001;
        nint railHwnd = 1002;
        nint worksHwnd = 1003;
        nint chromeHwnd = 9999;

        coordinator.RegisterHwnd(fabHwnd);
        coordinator.RegisterHwnd(railHwnd);
        coordinator.RegisterHwnd(worksHwnd);

        coordinator.ToggleLauncher();
        coordinator.SelectTool(DeckToolId.WorksDashboard);

        // Switching focus to Works panel or FAB keeps everything open.
        coordinator.HandleExternalFocusCheck(worksHwnd);
        Assert.True(coordinator.IsRailOpen);
        Assert.Equal(DeckToolId.WorksDashboard, coordinator.ActiveTool);

        coordinator.HandleExternalFocusCheck(fabHwnd);
        Assert.True(coordinator.IsRailOpen);
        Assert.Equal(DeckToolId.WorksDashboard, coordinator.ActiveTool);

        // Focusing an external window collapses rail and panel cleanly.
        coordinator.HandleExternalFocusCheck(chromeHwnd);
        Assert.False(coordinator.IsRailOpen);
        Assert.Null(coordinator.ActiveTool);
    }

    [Fact]
    public void HandleEscape_ClosesPanelFirst_ThenCollapsesRail()
    {
        var coordinator = new FlowCoordinator();
        coordinator.ToggleLauncher();
        coordinator.SelectTool(DeckToolId.AwayNote);

        coordinator.HandleEscape();
        Assert.True(coordinator.IsRailOpen);
        Assert.Null(coordinator.ActiveTool);

        coordinator.HandleEscape();
        Assert.False(coordinator.IsRailOpen);
        Assert.Null(coordinator.ActiveTool);
    }

    [Fact]
    public void SelectTool_Settings_KeepsRailOpenAndSwitchesCleanly()
    {
        var coordinator = new FlowCoordinator();
        coordinator.ToggleLauncher();

        coordinator.SelectTool(DeckToolId.Settings);
        Assert.True(coordinator.IsRailOpen);
        Assert.Equal(DeckToolId.Settings, coordinator.ActiveTool);

        coordinator.SelectTool(DeckToolId.WorksDashboard);
        Assert.True(coordinator.IsRailOpen);
        Assert.Equal(DeckToolId.WorksDashboard, coordinator.ActiveTool);
    }
}
