using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LaunchDeck.Core.Network;

namespace LaunchDeck.UI.Panels;

public partial class LocalhostManagerPanel : DeckPanelWindow
{
    private readonly IPortScanner _scanner;
    private readonly IPortKiller _killer;
    private readonly Func<IReadOnlyDictionary<int, string>>? _knownPortLabelsProvider;
    private IReadOnlyList<ListeningPortInfo> _latestPorts = [];
    private bool _isScanning;

    public LocalhostManagerPanel(
        IPortScanner scanner,
        IPortKiller killer,
        Func<IReadOnlyDictionary<int, string>>? knownPortLabelsProvider = null)
    {
        _scanner = scanner;
        _killer = killer;
        _knownPortLabelsProvider = knownPortLabelsProvider;
        InitializeComponent();

        RefreshBtn.Click += async (_, _) => await RefreshAsync();
        ShowSystemToggle.Checked += (_, _) => RenderList();
        ShowSystemToggle.Unchecked += (_, _) => RenderList();
        SearchBox.TextChanged += (_, _) => RenderList();
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible)
            {
                await RefreshAsync();
            }
        };
    }

    public async Task RefreshAsync()
    {
        if (_isScanning)
        {
            return;
        }
        _isScanning = true;
        StatusBanner.Text = "Scanning listening ports...";

        try
        {
            var labels = _knownPortLabelsProvider?.Invoke();
            _latestPorts = await Task.Run(() => _scanner.ScanListeningPorts(labels));
            RenderList();
        }
        catch (Exception ex)
        {
            StatusBanner.Text = $"Scan failed: {ex.Message}";
        }
        finally
        {
            _isScanning = false;
        }
    }

    private void RenderList()
    {
        PortsHost.Children.Clear();
        bool showSystem = ShowSystemToggle.IsChecked == true;
        string query = (SearchBox.Text ?? string.Empty).Trim();

        var filtered = _latestPorts.Where(p =>
        {
            if (!showSystem && p.IsSystemProcess)
            {
                return false;
            }
            if (string.IsNullOrEmpty(query))
            {
                return true;
            }
            return p.Port.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)
                || p.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || p.Pid.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)
                || (p.MatchedWorkLabel?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
        }).ToList();

        int hiddenCount = _latestPorts.Count(p => p.IsSystemProcess);
        StatusBanner.Text = showSystem
            ? $"{filtered.Count} listening endpoints"
            : $"{filtered.Count} app listeners ({hiddenCount} system listeners hidden)";

        if (filtered.Count == 0)
        {
            PortsHost.Children.Add(new TextBlock
            {
                Text = "No matching listening ports.",
                Foreground = (Brush)FindResource("TextMutedBrush"),
                Margin = new Thickness(4, 16, 4, 4)
            });
            return;
        }

        foreach (ListeningPortInfo item in filtered)
        {
            PortsHost.Children.Add(CreatePortCard(item));
        }
    }

    private Border CreatePortCard(ListeningPortInfo item)
    {
        var card = new Border
        {
            Style = (Style)FindResource("DeckCardStyle"),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = new Border
        {
            Width = 9,
            Height = 9,
            CornerRadius = new CornerRadius(5),
            Background = (Brush)FindResource("SuccessBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        Grid.SetColumn(dot, 0);

        var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var topRow = new StackPanel { Orientation = Orientation.Horizontal };
        topRow.Children.Add(new TextBlock
        {
            Text = $":{item.Port}",
            FontFamily = (FontFamily)FindResource("DeckMonoFontFamily"),
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        topRow.Children.Add(new Border
        {
            Style = (Style)FindResource("DeckPillBadgeStyle"),
            Margin = new Thickness(8, 0, 0, 0),
            Child = new TextBlock
            {
                Text = item.AddressFamilies,
                FontSize = 10.5,
                Foreground = (Brush)FindResource("AccentHoverBrush")
            }
        });
        if (!string.IsNullOrEmpty(item.MatchedWorkLabel))
        {
            topRow.Children.Add(new Border
            {
                Style = (Style)FindResource("DeckPillBadgeStyle"),
                Background = new SolidColorBrush(Color.FromArgb(40, 34, 197, 94)),
                Margin = new Thickness(6, 0, 0, 0),
                Child = new TextBlock
                {
                    Text = item.MatchedWorkLabel,
                    FontSize = 10.5,
                    Foreground = (Brush)FindResource("SuccessBrush")
                }
            });
        }

        infoStack.Children.Add(topRow);
        infoStack.Children.Add(new TextBlock
        {
            Text = $"{item.ProcessName}  •  PID {item.Pid}  •  {item.LocalAddress}",
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(infoStack, 1);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };

        var openBtn = new Button
        {
            Style = (Style)FindResource("DeckGhostButtonStyle"),
            Content = "Open",
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 6, 0)
        };
        openBtn.Click += (_, _) => OpenInBrowser(item.Port);
        actions.Children.Add(openBtn);

        var killBtn = new Button
        {
            Style = (Style)FindResource("DeckDangerButtonStyle"),
            Content = "Kill",
            Padding = new Thickness(10, 5, 10, 5),
            IsEnabled = !item.IsProtected,
            ToolTip = item.IsProtected ? item.ProtectedReason : $"Terminate {item.ProcessName} (PID {item.Pid})"
        };
        killBtn.Click += async (_, _) => await KillListenerAsync(item);
        actions.Children.Add(killBtn);

        Grid.SetColumn(actions, 2);

        grid.Children.Add(dot);
        grid.Children.Add(infoStack);
        grid.Children.Add(actions);
        card.Child = grid;
        return card;
    }

    private void OpenInBrowser(int port)
    {
        try
        {
            Process.Start(new ProcessStartInfo($"http://localhost:{port}") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusBanner.Text = $"Open failed: {ex.Message}";
        }
    }

    private async Task KillListenerAsync(ListeningPortInfo item)
    {
        var result = await Task.Run(() => _killer.KillByPid(item.Pid, item.ProcessName));
        StatusBanner.Text = result.Message;
        await RefreshAsync();
    }
}
