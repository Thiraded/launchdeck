using System.Diagnostics;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using LaunchDeck.Core.Logging;
using LaunchDeck.Core.Tasks;

namespace LaunchDeck.UI.Panels;

public partial class LogViewerPanel : DeckPanelWindow
{
    private static readonly SolidColorBrush LinkBrush = CreateFrozenBrush(Color.FromRgb(96, 165, 250));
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
        IReadOnlyList<LogRun> runs = AnsiParser.ParseLineWithLinks(raw);

        Hyperlink? activeLink = null;
        string? activeLinkUrl = null;

        foreach (LogRun run in runs)
        {
            if (string.IsNullOrEmpty(run.LinkUrl))
            {
                activeLink = null;
                activeLinkUrl = null;
                Brush? fg = null;
                if (!string.IsNullOrEmpty(run.ColorHex))
                {
                    fg = new SolidColorBrush((Color)ColorConverter.ConvertFromString(run.ColorHex));
                }
                para.Inlines.Add(MakeRun(run.Text, fg, run.IsBold));
            }
            else
            {
                if (activeLink is null || !string.Equals(activeLinkUrl, run.LinkUrl, StringComparison.Ordinal))
                {
                    string url = run.LinkUrl;
                    activeLink = new Hyperlink { Foreground = LinkBrush };
                    activeLink.Click += (_, _) =>
                    {
                        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
                    };
                    para.Inlines.Add(activeLink);
                    activeLinkUrl = url;
                }

                activeLink.Inlines.Add(MakeRun(run.Text, foreground: null, run.IsBold));
            }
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

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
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
