namespace LaunchDeck.Core.Models;

public readonly record struct RectD(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public double CenterX => Left + Width / 2.0;
    public double CenterY => Top + Height / 2.0;

    public RectD Union(RectD other)
    {
        double left = Math.Min(Left, other.Left);
        double top = Math.Min(Top, other.Top);
        double right = Math.Max(Right, other.Right);
        double bottom = Math.Max(Bottom, other.Bottom);
        return new RectD(left, top, right - left, bottom - top);
    }
}

public sealed record SpeedDialLayoutResult(
    bool IsLeftSide,
    bool ExpandUp,
    bool ExitFallbackSide,
    RectD MainRail,
    RectD ExitRail,
    RectD SettingsRail);

/// <summary>
/// Pure geometry calculator for the v1-style Speed Dial layout:
/// supports Left/Right edge mirroring, Up/Down expansion, side-rail Settings,
/// and opposite-side Exit with horizontal fallback when pinned against the screen edge.
/// </summary>
public static class SpeedDialLayoutCalculator
{
    public static SpeedDialLayoutResult ComputeLayout(
        RectD fab,
        RectD workArea,
        double mainWidth,
        double mainHeight,
        double exitWidth,
        double exitHeight,
        double settingsWidth,
        double settingsHeight,
        double gap = 6.0,
        double iconEdgeInset = 10.0)
    {
        bool isLeftSide = fab.CenterX < workArea.Left + workArea.Width / 2.0;
        bool expandUp = (fab.Top - mainHeight - gap) >= workArea.Top;

        double rawMainLeft = isLeftSide
            ? fab.Left - iconEdgeInset
            : fab.Right - mainWidth + iconEdgeInset;
        double mainLeft = Clamp(rawMainLeft, workArea.Left, workArea.Right - mainWidth);

        double rawMainTop = expandUp
            ? fab.Top - mainHeight - gap
            : fab.Bottom + gap;
        double mainTop = Clamp(rawMainTop, workArea.Top, workArea.Bottom - mainHeight);

        var mainRail = new RectD(Math.Round(mainLeft), Math.Round(mainTop), mainWidth, mainHeight);

        double settingsTop = Clamp(fab.CenterY - settingsHeight / 2.0, workArea.Top, workArea.Bottom - settingsHeight);
        double rawSettingsLeft = isLeftSide
            ? fab.Right + gap
            : fab.Left - settingsWidth - gap;
        double settingsLeft = Clamp(rawSettingsLeft, workArea.Left, workArea.Right - settingsWidth);

        var settingsRail = new RectD(Math.Round(settingsLeft), Math.Round(settingsTop), settingsWidth, settingsHeight);

        bool exitFallbackSide;
        double exitLeft;
        double exitTop;

        if (expandUp)
        {
            double belowTop = fab.Bottom + gap;
            if (belowTop + exitHeight <= workArea.Bottom)
            {
                exitFallbackSide = false;
                double rawExitLeft = isLeftSide
                    ? fab.Left - iconEdgeInset
                    : fab.Right - exitWidth + iconEdgeInset;
                exitLeft = Clamp(rawExitLeft, workArea.Left, workArea.Right - exitWidth);
                exitTop = belowTop;
            }
            else
            {
                exitFallbackSide = true;
                exitTop = Clamp(fab.CenterY - exitHeight / 2.0, workArea.Top, workArea.Bottom - exitHeight);
                double rawExitLeft = isLeftSide
                    ? settingsLeft + settingsWidth + gap
                    : settingsLeft - exitWidth - gap;
                exitLeft = Clamp(rawExitLeft, workArea.Left, workArea.Right - exitWidth);
            }
        }
        else
        {
            double aboveTop = fab.Top - exitHeight - gap;
            if (aboveTop >= workArea.Top)
            {
                exitFallbackSide = false;
                double rawExitLeft = isLeftSide
                    ? fab.Left - iconEdgeInset
                    : fab.Right - exitWidth + iconEdgeInset;
                exitLeft = Clamp(rawExitLeft, workArea.Left, workArea.Right - exitWidth);
                exitTop = aboveTop;
            }
            else
            {
                exitFallbackSide = true;
                exitTop = Clamp(fab.CenterY - exitHeight / 2.0, workArea.Top, workArea.Bottom - exitHeight);
                double rawExitLeft = isLeftSide
                    ? settingsLeft + settingsWidth + gap
                    : settingsLeft - exitWidth - gap;
                exitLeft = Clamp(rawExitLeft, workArea.Left, workArea.Right - exitWidth);
            }
        }

        var exitRail = new RectD(Math.Round(exitLeft), Math.Round(exitTop), exitWidth, exitHeight);

        return new SpeedDialLayoutResult(
            isLeftSide,
            expandUp,
            exitFallbackSide,
            mainRail,
            exitRail,
            settingsRail);
    }

    private static double Clamp(double value, double min, double max)
    {
        if (max < min)
        {
            return min;
        }
        return Math.Clamp(value, min, max);
    }
}
