namespace LaunchDeck.Core.Models;

/// <summary>
/// Tools exposed in LaunchDeck v2. Sticky Note is permanently retired.
/// </summary>
public enum DeckToolId
{
    WorksDashboard,
    LocalhostManager,
    AwayNote,
    QuickJump,
    LogViewer,
    Settings
}

public sealed record SpeedDialToolDescriptor(
    DeckToolId Id,
    string Label,
    string Glyph,
    string AccentHex,
    string Description);

/// <summary>
/// Canonical Speed Dial tool descriptors (Sticky Note retired and excluded).
/// </summary>
public static class DeckToolRegistry
{
    public static IReadOnlyList<SpeedDialToolDescriptor> SpeedDialTools { get; } =
    [
        new(DeckToolId.WorksDashboard, "Works", "\uE768", "#4F8CFF", "Start, stop, and inspect managed works"),
        new(DeckToolId.LocalhostManager, "Localhost", "\uE774", "#22C55E", "Inspect all listening ports and free ports safely"),
        new(DeckToolId.AwayNote, "Away Note", "\uE708", "#F59E0B", "Display fullscreen AFK overlay"),
        new(DeckToolId.QuickJump, "Projects", "\uE8B7", "#A855F7", "Open workspace directories in VS Code")
    ];
}
