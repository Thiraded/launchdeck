using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LaunchDeck.Core.Tasks;
using LaunchDeck.UI.Interop;
using LaunchDeck.UI.Services;

namespace LaunchDeck.UI.Panels;

public partial class WorksDashboardPanel : DeckPanelWindow
{
    private readonly string _manifestPath;
    private readonly TaskSupervisor _supervisor;
    private readonly Action<WorkItem> _openLogs;
    private readonly FlowCoordinator? _coordinator;
    private TaskManifest _manifest = new();

    public WorksDashboardPanel(
        string manifestPath,
        TaskSupervisor supervisor,
        Action<WorkItem> openLogs,
        FlowCoordinator? coordinator = null)
    {
        _manifestPath = manifestPath;
        _supervisor = supervisor;
        _openLogs = openLogs;
        _coordinator = coordinator;
        InitializeComponent();

        RefreshBtn.Click += (_, _) => ReloadAndRender();
        FilterBox.TextChanged += (_, _) => RenderList();
        NewWorkBtn.Click += (_, _) => OpenWorkEditor(editing: null);
        StartAllBtn.Click += async (_, _) => await RunForAllAsync(start: true);
        StopAllBtn.Click += async (_, _) => await RunForAllAsync(start: false);

        _supervisor.WorkStateChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Dispatcher.BeginInvoke(RenderList);
            }
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                ReloadAndRender();
            }
        };
    }

    public void ReloadAndRender()
    {
        _manifest = TaskManifest.Load(_manifestPath);
        RenderList();
    }

    private void OpenWorkEditor(WorkItem? editing)
    {
        var dialog = new WorkEditorDialog(
            _manifest.CreateSlugId,
            editing,
            () => _coordinator?.BeginModalOperation(),
            () => _coordinator?.EndModalOperation());
        dialog.SourceInitialized += (_, _) => _coordinator?.RegisterHwnd(Win32Topmost.GetWindowHandle(dialog));
        dialog.Closed += (_, _) => _coordinator?.UnregisterHwnd(Win32Topmost.GetWindowHandle(dialog));
        dialog.CloseRequested += (_, _) => dialog.Close();

        dialog.WorkSaved += (_, saved) =>
        {
            int idx = _manifest.Works.FindIndex(w => string.Equals(w.Id, saved.Id, StringComparison.Ordinal));
            if (idx >= 0)
            {
                _manifest.Works[idx] = saved;
            }
            else
            {
                _manifest.Works.Add(saved);
            }

            TaskManifest.Save(_manifestPath, _manifest);
            StatusText.Text = idx >= 0 ? $"Updated {saved.Label}" : $"Added {saved.Label}";
            RenderList();
        };

        dialog.PositionNear(new Rect(Left, Top, ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height));
        dialog.ShowAnimated();
        dialog.Activate();
    }

    private async Task DeleteWorkAsync(WorkItem work)
    {
        if (_supervisor.GetState(work) == TaskRunState.Managed)
        {
            await _supervisor.StopWorkAsync(work);
        }

        _manifest.Works.RemoveAll(w => string.Equals(w.Id, work.Id, StringComparison.Ordinal));
        TaskManifest.Save(_manifestPath, _manifest);
        StatusText.Text = $"Removed {work.Label}";
        RenderList();
    }

    private void RenderList()
    {
        WorksHost.Children.Clear();
        string query = (FilterBox.Text ?? string.Empty).Trim();

        var items = _manifest.Works.Where(w =>
            string.IsNullOrEmpty(query)
            || w.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
            || w.Id.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        int managedCount = 0;
        foreach (WorkItem work in items)
        {
            TaskRunState state = _supervisor.GetState(work);
            if (state == TaskRunState.Managed)
            {
                managedCount++;
            }
            WorksHost.Children.Add(CreateWorkCard(work, state));
        }

        if (items.Count == 0)
        {
            WorksHost.Children.Add(new TextBlock
            {
                Text = "No works yet. Click '+ New Work' above to add one.",
                Foreground = (Brush)FindResource("TextMutedBrush"),
                Margin = new Thickness(4, 16, 4, 4)
            });
        }

        StatusText.Text = $"{items.Count} work(s)  •  {managedCount} managed running";
    }

    private Border CreateWorkCard(WorkItem work, TaskRunState state)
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

        Brush dotBrush = state switch
        {
            TaskRunState.Managed => (Brush)FindResource("SuccessBrush"),
            TaskRunState.External => (Brush)FindResource("WarningBrush"),
            _ => (Brush)FindResource("TextMutedBrush")
        };

        string badgeText = state switch
        {
            TaskRunState.Managed => "Managed",
            TaskRunState.External => "External",
            _ => "Stopped"
        };

        var dot = new Border
        {
            Width = 9,
            Height = 9,
            CornerRadius = new CornerRadius(5),
            Background = dotBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        Grid.SetColumn(dot, 0);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(work.Label) ? work.Id : work.Label,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        titleRow.Children.Add(new Border
        {
            Style = (Style)FindResource("DeckPillBadgeStyle"),
            Margin = new Thickness(8, 0, 0, 0),
            Background = state == TaskRunState.Managed
                ? new SolidColorBrush(Color.FromArgb(40, 34, 197, 94))
                : state == TaskRunState.External
                    ? new SolidColorBrush(Color.FromArgb(40, 245, 158, 11))
                    : new SolidColorBrush(Color.FromArgb(30, 148, 163, 184)),
            Child = new TextBlock
            {
                Text = badgeText,
                FontSize = 10.5,
                Foreground = dotBrush
            }
        });
        info.Children.Add(titleRow);
        info.Children.Add(new TextBlock
        {
            Text = work.Id,
            FontSize = 11,
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetColumn(info, 1);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };

        var logBtn = new Button
        {
            Style = (Style)FindResource("DeckIconButtonStyle"),
            Content = "\uE756",
            ToolTip = "View logs",
            Margin = new Thickness(0, 0, 2, 0)
        };
        logBtn.Click += (_, _) => _openLogs(work);
        actions.Children.Add(logBtn);

        var editBtn = new Button
        {
            Style = (Style)FindResource("DeckIconButtonStyle"),
            Content = "\uE70F",
            ToolTip = "Edit work",
            Margin = new Thickness(0, 0, 2, 0)
        };
        editBtn.Click += (_, _) => OpenWorkEditor(work);
        actions.Children.Add(editBtn);

        var delBtn = new Button
        {
            Style = (Style)FindResource("DeckIconButtonStyle"),
            Content = "\uE74D",
            ToolTip = "Delete work",
            Margin = new Thickness(0, 0, 6, 0)
        };
        delBtn.Click += async (_, _) => await DeleteWorkAsync(work);
        actions.Children.Add(delBtn);

        bool isRunning = state != TaskRunState.Stopped;
        var primaryBtn = new Button
        {
            Style = (Style)FindResource(isRunning ? "DeckDangerButtonStyle" : "DeckPrimaryButtonStyle"),
            Content = isRunning ? "Stop" : "Start",
            Padding = new Thickness(12, 5, 12, 5)
        };
        primaryBtn.Click += async (_, _) =>
        {
            var res = isRunning
                ? await _supervisor.StopWorkAsync(work)
                : await _supervisor.StartWorkAsync(work);
            StatusText.Text = res.Message;
            RenderList();
        };
        actions.Children.Add(primaryBtn);

        Grid.SetColumn(actions, 2);
        grid.Children.Add(dot);
        grid.Children.Add(info);
        grid.Children.Add(actions);
        card.Child = grid;
        return card;
    }

    private async Task RunForAllAsync(bool start)
    {
        foreach (WorkItem work in _manifest.Works)
        {
            TaskActionResult res = start
                ? await _supervisor.StartWorkAsync(work)
                : await _supervisor.StopWorkAsync(work);
            StatusText.Text = res.Message;
        }
        RenderList();
    }
}
