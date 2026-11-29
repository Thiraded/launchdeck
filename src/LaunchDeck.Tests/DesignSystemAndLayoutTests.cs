using System.IO;
using System.Windows;
using System.Windows.Markup;
using LaunchDeck.UI.Panels;

namespace LaunchDeck.Tests;

public sealed class DesignSystemAndLayoutTests
{
    [Fact]
    public void DesignSystem_ParsesAndExposesRequiredTokens()
    {
        Exception? captured = null;
        ResourceDictionary? dict = null;

        var thread = new Thread(() =>
        {
            try
            {
                _ = typeof(DeckPanelWindow).Assembly;
                if (Application.ResourceAssembly is null)
                {
                    Application.ResourceAssembly = typeof(DeckPanelWindow).Assembly;
                }
                dict = (ResourceDictionary)Application.LoadComponent(
                    new Uri("/LaunchDeck.UI;component/Theme/DesignSystem.xaml", UriKind.Relative));
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(captured);
        Assert.NotNull(dict);

        string[] requiredKeys =
        [
            "DeckFontFamily",
            "PanelCornerRadius",
            "CardCornerRadius",
            "PillCornerRadius",
            "SurfaceBrush",
            "CardBrush",
            "AccentBrush",
            "DangerBrush",
            "DeckPrimaryButtonStyle",
            "DeckGhostButtonStyle",
            "DeckDangerButtonStyle",
            "DeckCardStyle",
            "DeckPanelWindowStyle"
        ];
        foreach (string key in requiredKeys)
        {
            Assert.True(dict!.Contains(key), $"DesignSystem.xaml missing key '{key}'");
        }
    }

    [Fact]
    public void ComputeAnchorPosition_PlacesLeftOfAnchor_AndFlipsOnLeftOverflow()
    {
        var workArea = new Rect(0, 0, 1920, 1040);
        var panelSize = new Size(460, 540);

        // Anchor on right side -> panel sits to the left with 14px gap.
        var rightAnchor = new Rect(1820, 900, 56, 56);
        Point posLeft = DeckPanelWindow.ComputeAnchorPosition(rightAnchor, panelSize, workArea, gap: 14);
        Assert.Equal(1820 - 460 - 14, posLeft.X);
        Assert.Equal(956 - 540, posLeft.Y);

        // Anchor near left edge -> panel flips to the right of anchor.
        var leftAnchor = new Rect(20, 200, 56, 56);
        Point posRight = DeckPanelWindow.ComputeAnchorPosition(leftAnchor, panelSize, workArea, gap: 14);
        Assert.Equal(20 + 56 + 14, posRight.X);
        Assert.Equal(0, posRight.Y); // clamped to top workArea
    }

    [Fact]
    public void ComputeAnchorPosition_SupportsNegativeMultiMonitorCoordinates()
    {
        var leftMonitor = new Rect(-1920, 0, 1920, 1040);
        var panelSize = new Size(460, 540);
        var anchor = new Rect(-100, 900, 56, 56);

        Point pos = DeckPanelWindow.ComputeAnchorPosition(anchor, panelSize, leftMonitor, gap: 14);
        Assert.InRange(pos.X, leftMonitor.Left, leftMonitor.Right - panelSize.Width);
        Assert.InRange(pos.Y, leftMonitor.Top, leftMonitor.Bottom - panelSize.Height);
    }
}
