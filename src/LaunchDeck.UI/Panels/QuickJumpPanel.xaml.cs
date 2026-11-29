using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LaunchDeck.Core.Tasks;

namespace LaunchDeck.UI.Panels;

public partial class QuickJumpPanel : DeckPanelWindow
{
    private readonly string _repoRoot;
    private readonly Func<TaskManifest> _manifestLoader;

    public QuickJumpPanel(string repoRoot, Func<TaskManifest> manifestLoader)
    {
        _repoRoot = repoRoot;
        _manifestLoader = manifestLoader;
        InitializeComponent();

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                RenderProjects();
            }
        };
    }

    private void RenderProjects()
    {
        ProjectsHost.Children.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<(string Name, string Dir)>();

        void TryAdd(string name, string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }
            string full = Path.GetFullPath(path);
            if (Directory.Exists(full) && seen.Add(full))
            {
                entries.Add((name, full));
            }
        }

        TryAdd("LaunchDeck (Launcher)", _repoRoot);
        TaskManifest manifest = _manifestLoader();
        foreach (WorkItem w in manifest.Works)
        {
            string? dir = null;
            if (w.Vars is not null)
            {
                w.Vars.TryGetValue("PROJECT", out dir);
                dir ??= w.Vars.TryGetValue("APPDIR", out string? appDir) ? appDir : null;
            }
            dir ??= TaskManifest.ResolveWorkCommand(w, _repoRoot).WorkingDirectory;
            TryAdd(string.IsNullOrWhiteSpace(w.Label) ? w.Id : w.Label, dir);
        }

        foreach (var (name, dir) in entries)
        {
            var card = new Border
            {
                Style = (Style)FindResource("DeckCardStyle"),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextPrimaryBrush")
            });
            info.Children.Add(new TextBlock
            {
                Text = dir,
                FontSize = 11,
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(info, 0);

            var openBtn = new Button
            {
                Style = (Style)FindResource("DeckPrimaryButtonStyle"),
                Content = "Open",
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(8, 0, 0, 0)
            };
            openBtn.Click += (_, _) => OpenInVsCode(dir);
            Grid.SetColumn(openBtn, 1);

            grid.Children.Add(info);
            grid.Children.Add(openBtn);
            card.Child = grid;
            ProjectsHost.Children.Add(card);
        }
    }

    private static void OpenInVsCode(string dir)
    {
        try
        {
            Process.Start(new ProcessStartInfo("code", $"\"{dir}\"")
            {
                UseShellExecute = true,
                CreateNoWindow = true
            });
        }
        catch
        {
            // Ignore missing code CLI gracefully.
        }
    }
}
