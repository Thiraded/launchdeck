using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using LaunchDeck.Core.Logging;
using LaunchDeck.Core.Tasks;

namespace LaunchDeck.UI.Panels;

public partial class LogViewerPanel : DeckPanelWindow
{
    private static readonly Regex UrlRegex = new(@"https?://[^\s\)\]>""']+", RegexOptions.Compiled);
    private readonly TaskSupervisor _supervisor;
    private WorkItem? _currentWork;

    public LogViewerPanel(TaskSupervisor supervisor)
    {
        _supervisor = supervisor;
        InitializeComponent();

        _supervisor.LogLineAppended += (_, args) =>
        {
            if (_currentWork is not null && args.WorkId == _currentWork.Id && IsVisible)
            {
                Dispatcher.BeginInvoke(() => AppendFormattedLine(args.Line));
            }
        };

        ClearBtn.Click += (_, _) =>
        {
            if (_currentWork is not null)
            {
                _supervisor.GetLogBuffer(_currentWork.Id).Clear();
            }
            LogBox.Document.Blocks.Clear();
        };
    }

    public void AttachWork(WorkItem work)
    {
        _currentWork = work;
        PanelTitle = $"{work.Label} — Logs";
        string logPath = _supervisor.GetWorkLogPath(work);
        PanelSubtitle = logPath;

        LogBox.Document.Blocks.Clear();
        var liveLines = _supervisor.GetLogBuffer(work.Id).Snapshot();
        IReadOnlyList<string> lines = liveLines.Count > 0
            ? liveLines
            : LogRingBuffer.LoadTailFromFile(logPath, maxLines: 150);

        foreach (string line in lines)
        {
            AppendFormattedLine(line);
        }
    }

    private void AppendFormattedLine(string raw)
    {
        var para = new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
        foreach (AnsiSegment seg in AnsiParser.ParseLine(raw))
        {
            Brush? fg = null;
            if (!string.IsNullOrEmpty(seg.ColorHex))
            {
                fg = new SolidColorBrush((Color)ColorConverter.ConvertFromString(seg.ColorHex));
            }
            AppendWithLinks(para, seg.Text, fg, seg.IsBold);
        }

        LogBox.Document.Blocks.Add(para);
        while (LogBox.Document.Blocks.Count > 1000)
        {
            LogBox.Document.Blocks.Remove(LogBox.Document.Blocks.FirstBlock);
        }

        if (AutoScrollToggle.IsChecked == true)
        {
            LogBox.ScrollToEnd();
        }
    }

    private static void AppendWithLinks(Paragraph para, string text, Brush? foreground, bool bold)
    {
        int cursor = 0;
        foreach (Match m in UrlRegex.Matches(text))
        {
            if (m.Index > cursor)
            {
                para.Inlines.Add(MakeRun(text[cursor..m.Index], foreground, bold));
            }

            var link = new Hyperlink(new Run(m.Value))
            {
                Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250))
            };
            string url = m.Value;
            link.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
            };
            para.Inlines.Add(link);
            cursor = m.Index + m.Length;
        }

        if (cursor < text.Length)
        {
            para.Inlines.Add(MakeRun(text[cursor..], foreground, bold));
        }
    }

    private static Run MakeRun(string text, Brush? foreground, bool bold)
    {
        var run = new Run(text);
        if (foreground is not null)
        {
            run.Foreground = foreground;
        }
        if (bold)
        {
            run.FontWeight = FontWeights.Bold;
        }
        return run;
    }
}
