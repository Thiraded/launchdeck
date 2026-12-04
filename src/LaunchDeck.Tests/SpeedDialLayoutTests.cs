using LaunchDeck.Core.Models;

namespace LaunchDeck.Tests;

public sealed class SpeedDialLayoutTests
{
    private static readonly RectD WorkArea = new(0, 0, 1920, 1040);

    [Fact]
    public void RightCorner_WithRoomBelow_ExpandsUpAndPlacesExitBelowAndSettingsLeft()
    {
        var fab = new RectD(1820, 900, 54, 54);
        SpeedDialLayoutResult layout = SpeedDialLayoutCalculator.ComputeLayout(
            fab,
            WorkArea,
            mainWidth: 220,
            mainHeight: 220,
            exitWidth: 116,
            exitHeight: 52,
            settingsWidth: 140,
            settingsHeight: 52);

        Assert.False(layout.IsLeftSide);
        Assert.True(layout.ExpandUp);
        Assert.False(layout.ExitFallbackSide);

        Assert.Equal(1664, layout.MainRail.Left); // fab.Right (1874) - 220 + 10
        Assert.Equal(674, layout.MainRail.Top);   // fab.Top (900) - 220 - 6

        Assert.Equal(960, layout.ExitRail.Top);   // fab.Bottom (954) + 6
        Assert.Equal(1768, layout.ExitRail.Left); // fab.Right (1874) - 116 + 10

        Assert.Equal(1674, layout.SettingsRail.Left); // fab.Left (1820) - 140 - 6
        Assert.Equal(901, layout.SettingsRail.Top);   // centered on fab.CenterY (927) - 26
    }

    [Fact]
    public void RightCorner_PinnedToTaskbar_FallsBackExitHorizontallyBesideSettings()
    {
        var fab = new RectD(1840, 976, 54, 54); // fab.Bottom = 1030, only 10px from 1040
        SpeedDialLayoutResult layout = SpeedDialLayoutCalculator.ComputeLayout(
            fab,
            WorkArea,
            mainWidth: 220,
            mainHeight: 220,
            exitWidth: 116,
            exitHeight: 52,
            settingsWidth: 140,
            settingsHeight: 52);

        Assert.False(layout.IsLeftSide);
        Assert.True(layout.ExpandUp);
        Assert.True(layout.ExitFallbackSide);

        Assert.Equal(1694, layout.SettingsRail.Left);
        Assert.Equal(1572, layout.ExitRail.Left); // settingsLeft (1694) - 116 - 6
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
            mainHeight: 220,
            exitWidth: 116,
            exitHeight: 52,
            settingsWidth: 140,
            settingsHeight: 52);

        Assert.True(layout.IsLeftSide);
        Assert.True(layout.ExpandUp);
        Assert.False(layout.ExitFallbackSide);

        Assert.Equal(14, layout.MainRail.Left);  // fab.Left (24) - 10
        Assert.Equal(674, layout.MainRail.Top);

        Assert.Equal(14, layout.ExitRail.Left);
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
            mainHeight: 220,
            exitWidth: 116,
            exitHeight: 52,
            settingsWidth: 140,
            settingsHeight: 52);

        Assert.True(layout.IsLeftSide);
        Assert.False(layout.ExpandUp);
        Assert.True(layout.ExitFallbackSide);

        Assert.Equal(14, layout.MainRail.Left);
        Assert.Equal(76, layout.MainRail.Top); // fab.Bottom (70) + 6

        Assert.Equal(84, layout.SettingsRail.Left);
        Assert.Equal(230, layout.ExitRail.Left); // settingsLeft (84) + 140 + 6
    }
}
