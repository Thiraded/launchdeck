using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LaunchDeck.UI.Panels;

public partial class AwayNotePanel : DeckPanelWindow
{
    private static readonly string[] Presets =
    [
        "ห้องน้ำ",
        "อาบน้ำ",
        "ล้างจาน",
        "ทำกับข้าว",
        "กินข้าว",
        "ซื้อของ",
        "7-11",
        "ไปตลาด",
        "นอนเล่น",
        "อู้"
    ];

    public AwayNotePanel()
    {
        InitializeComponent();

        foreach (string preset in Presets)
        {
            var chip = new Button
            {
                Style = (Style)FindResource("DeckGhostButtonStyle"),
                Content = preset,
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(10, 5, 10, 5)
            };
            chip.Click += (_, _) =>
            {
                NoteInput.Text = preset;
                NoteInput.CaretIndex = preset.Length;
                NoteInput.Focus();
            };
            PresetHost.Children.Add(chip);
        }

        StartAwayBtn.Click += (_, _) => ActivateOverlay();
        NoteInput.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                ActivateOverlay();
                e.Handled = true;
            }
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                NoteInput.Focus();
            }
        };
    }

    private void ActivateOverlay()
    {
        string text = NoteInput.Text;
        HideAnimated();
        var overlay = new AwayOverlayWindow(text);
        overlay.ShowOverlay();
    }
}
