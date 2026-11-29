using System.Text.RegularExpressions;

namespace LaunchDeck.Core.Logging;

public sealed record AnsiSegment(string Text, string? ColorHex, bool IsBold);

/// <summary>
/// Parses ANSI SGR escape sequences into styled text segments for LogViewerPanel.
/// </summary>
public static partial class AnsiParser
{
    [GeneratedRegex(@"\x1B\[([0-9;]*)m")]
    private static partial Regex SgrRegex();

    private static readonly Dictionary<int, string> BasicColors = new()
    {
        [30] = "#64748B",
        [31] = "#F87171",
        [32] = "#4ADE80",
        [33] = "#FACC15",
        [34] = "#60A5FA",
        [35] = "#C084FC",
        [36] = "#22D3EE",
        [37] = "#F1F5F9",
        [90] = "#94A3B8",
        [91] = "#FCA5A5",
        [92] = "#86EFAC",
        [93] = "#FDE047",
        [94] = "#93C5FD",
        [95] = "#D8B4FE",
        [96] = "#67E8F9",
        [97] = "#FFFFFF"
    };

    public static IReadOnlyList<AnsiSegment> ParseLine(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return [];
        }

        var segments = new List<AnsiSegment>();
        string? currentColor = null;
        bool currentBold = false;
        int cursor = 0;

        foreach (Match match in SgrRegex().Matches(raw))
        {
            if (match.Index > cursor)
            {
                segments.Add(new AnsiSegment(raw[cursor..match.Index], currentColor, currentBold));
            }

            string codeText = match.Groups[1].Value;
            if (string.IsNullOrEmpty(codeText))
            {
                currentColor = null;
                currentBold = false;
            }
            else
            {
                foreach (string part in codeText.Split(';'))
                {
                    if (!int.TryParse(part, out int code))
                    {
                        continue;
                    }
                    if (code == 0 || code == 39)
                    {
                        currentColor = null;
                        if (code == 0)
                        {
                            currentBold = false;
                        }
                    }
                    else if (code == 1)
                    {
                        currentBold = true;
                    }
                    else if (code == 22)
                    {
                        currentBold = false;
                    }
                    else if (BasicColors.TryGetValue(code, out string? hex))
                    {
                        currentColor = hex;
                    }
                }
            }

            cursor = match.Index + match.Length;
        }

        if (cursor < raw.Length)
        {
            segments.Add(new AnsiSegment(raw[cursor..], currentColor, currentBold));
        }

        return segments;
    }
}
