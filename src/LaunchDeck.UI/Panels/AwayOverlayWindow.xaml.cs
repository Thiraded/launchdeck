using System.Windows.Input;

namespace LaunchDeck.UI.Panels;

public partial class AwayOverlayWindow : DeckOverlayWindow
{
    public AwayOverlayWindow(string message)
    {
        InitializeComponent();
        MessageLabel.Text = string.IsNullOrWhiteSpace(message) ? "Away from keyboard" : message.Trim();

        MouseDown += (_, _) => DismissOverlay();
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.Space or Key.Enter)
            {
                DismissOverlay();
                e.Handled = true;
            }
        };
    }
}
