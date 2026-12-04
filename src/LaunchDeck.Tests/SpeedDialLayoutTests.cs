using LaunchDeck.Core.Models;

namespace LaunchDeck.Tests;

public sealed class SpeedDialLayoutTests
{
    private static readonly RectD WorkArea = new(0, 0, 1920, 1040);

    [Fact]
    public void RightCorner_WithRoomBelow_ExpandsUpAndCentersIconExitBelow()
    {
        var fab = new RectD(1820, 900, 54, 54);
        SpeedDialLayoutResult layout = SpeedDialLayoutCalculator.ComputeLayout(
            fab,
            WorkArea,
            mainWidth: 220,
            mainHeight: 260,
            exitWidth: 52,
            exitHeight: 52,
            settingsWidth: 52,
            settingsHeight: 52);

        Assert.False(layout.IsLeftSide);
        Assert.True(layout.ExpandUp);
        Assert.False(layout.ExitFallbackSide);

        Assert.Equal(1664, layout.MainRail.Left); // fab.Right (1874) - 220 + 10
        Assert.Equal(634, layout.MainRail.Top);   // fab.Top (900) - 260 - 6

        Assert.Equal(960, layout.ExitRail.Top);   // fab.Bottom (954) + 6
        Assert.Equal(1821, layout.ExitRail.Left); // fab.CenterX (1847) - 26

        Assert.Equal(1762, layout.SettingsRail.Left); // fab.Left (1820) - 52 - 6
        Assert.Equal(901, layout.SettingsRail.Top);   // fab.CenterY (927) - 26
    }

    [Fact]
    public void RightCorner_PinnedToTaskbar_FallsBackExitHorizontallyBesideSettings()
    {
        var fab = new RectD(1840, 976, 54, 54);
        SpeedDialLayoutResult layout = SpeedDialLayoutCalculator.ComputeLayout(
            fab,
            WorkArea,
            mainWidth: 220,
            mainHeight: 260,
            exitWidth: 52,
            exitHeight: 52,
            settingsWidth: 52,
            settingsHeight: 52);

        Assert.False(layout.IsLeftSide);
        Assert.True(layout.ExpandUp);
        Assert.True(layout.ExitFallbackSide);

        Assert.Equal(1782, layout.SettingsRail.Left); // 1840 - 52 - 6
        Assert.Equal(1724, layout.ExitRail.Left);     // 1782 - 52 - 6
        Assert.Equal(977, layout.ExitRail.Top);
        Assert.True(layout.ExitRail.Bottom <= WorkArea.Bottom);
    }

    [Fact]
    public void LeftCorner_WithRoomBelow_MirrorsMainRailLeftAlignedAndSettingsRight()
    {
        var fab = new RectD(24, 900, 54, 54);
        SpeedDialLayoutResult layout = SpeedDialLayoutCalculator.ComputeLayout(
            fab,
            WorkArea,
            mainWidth: 220,
            mainHeight: 260,
            exitWidth: 52,
            exitHeight: 52,
            settingsWidth: 52,
            settingsHeight: 52);

        Assert.True(layout.IsLeftSide);
        Assert.True(layout.ExpandUp);
        Assert.False(layout.ExitFallbackSide);

        Assert.Equal(14, layout.MainRail.Left);  // fab.Left (24) - 10
        Assert.Equal(634, layout.MainRail.Top);

        Assert.Equal(25, layout.ExitRail.Left);  // fab.CenterX (51) - 26
        Assert.Equal(960, layout.ExitRail.Top);

        Assert.Equal(84, layout.SettingsRail.Left); // fab.Right (78) + 6
    }

    [Fact]
    public void TopLeftCorner_WithoutRoomAbove_ExpandsDownAndPlacesExitFallbackRightOfSettings()
    {
        var fab = new RectD(24, 16, 54, 54);
        SpeedDialLayoutResult layout = SpeedDialLayoutCalculator.ComputeLayout(
            fab,
            WorkArea,
            mainWidth: 220,
            mainHeight: 260,
            exitWidth: 52,
            exitHeight: 52,
            settingsWidth: 52,
            settingsHeight: 52);

        Assert.True(layout.IsLeftSide);
        Assert.False(layout.ExpandUp);
        Assert.True(layout.ExitFallbackSide);

        Assert.Equal(14, layout.MainRail.Left);
        Assert.Equal(76, layout.MainRail.Top); // fab.Bottom (70) + 6

        Assert.Equal(84, layout.SettingsRail.Left);
        Assert.Equal(142, layout.ExitRail.Left); // settingsLeft (84) + 52 + 6
    }
}
