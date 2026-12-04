using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaunchDeck.Core.GoogleTasks;
using LaunchDeck.Core.StickyTasks;
using LaunchDeck.Core.System;
using LaunchDeck.UI.Services;

namespace LaunchDeck.UI.Panels;

public partial class StickyTasksPanel : DeckPanelWindow
{
    private static readonly string[] ReminderPresets =
    [
        "No reminder",
        "In 15 min",
        "In 30 min",
        "In 1 hour",
        "Today 17:00",
        "Tomorrow 09:00",
        "Custom (HH:mm)"
    ];

    private readonly StickyTaskStore _store;
    private readonly GoogleTasksSyncService _syncService;
    private readonly PinnedNoteManager _pinnedManager;
    private readonly AppSettings _settings;
    private readonly Action<StickyTaskItem> _triggerImmediateReminder;
    private readonly DispatcherTimer _countdownTimer;
    private readonly Dictionary<string, (TextBlock Icon, TextBlock Label)> _countdownBadges = new(StringComparer.Ordinal);
    private string? _expandedReminderTaskId;
    private bool _showCompleted;
    private bool _isSyncing;
    private bool _isUpdatingLists;

    public StickyTasksPanel(
        StickyTaskStore store,
        GoogleTasksSyncService syncService,
        PinnedNoteManager pinnedManager,
        AppSettings settings,
        Action<StickyTaskItem> triggerImmediateReminder)
    {
        _store = store;
        _syncService = syncService;
        _pinnedManager = pinnedManager;
        _settings = settings;
        _triggerImmediateReminder = triggerImmediateReminder;

        InitializeComponent();

        ReminderPresetCombo.ItemsSource = ReminderPresets;
        ReminderPresetCombo.SelectedIndex = 0;
        ReminderPresetCombo.SelectionChanged += (_, _) =>
        {
            bool isCustom = ReminderPresetCombo.SelectedItem as string == "Custom (HH:mm)";
            CustomTimeBox.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
            if (isCustom && string.IsNullOrWhiteSpace(CustomTimeBox.Text))
            {
                CustomTimeBox.Text = DateTime.Now.AddMinutes(30).ToString("HH:mm", CultureInfo.InvariantCulture);
            }
        };

        AddTaskBtn.Click += async (_, _) => await AddNewTaskAsync();
        NewTitleBox.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await AddNewTaskAsync();
            }
        };

        RefreshBtn.Click += async (_, _) => await SyncAndReloadAsync();
        EnableTasksApiBtn.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://console.cloud.google.com/apis/library/tasks.googleapis.com")
                {
                    UseShellExecute = true
                });
            }
            catch
            {
                // Ignore browser launch errors.
            }
        };
        TaskListComboBox.SelectionChanged += async (_, _) => await OnTaskListChangedAsync();
        ToggleCompletedBtn.Click += (_, _) =>
        {
            _showCompleted = !_showCompleted;
            RenderTasks();
        };

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += (_, _) => RefreshCountdownLabels();

        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible)
            {
                _countdownTimer.Start();
                RefreshAuthHeader();
                RenderTasks();
                if (_syncService.IsSignedIn)
                {
                    await LoadListsAndSyncAsync();
                }
            }
            else
            {
                _countdownTimer.Stop();
            }
        };

        Closed += (_, _) => _countdownTimer.Stop();
    }

    public void RefreshFromExternalChange()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshFromExternalChange);
            return;
        }
        RefreshAuthHeader();
        RenderTasks();
    }

    public void RefreshAuthHeader()
    {
        if (_syncService.IsSignedIn)
        {
            string email = _syncService.SignedInEmail ?? "Connected";
            AccountStatusText.Text = $"Google Tasks • {email}";
            SyncBadgeText.Text = _isSyncing ? "Syncing..." : (_syncService.LastError is null ? "Synced" : "Sync Error");
            SyncBadgeBorder.Background = _syncService.LastError is null
                ? new SolidColorBrush(Color.FromArgb(40, 34, 197, 94))
                : new SolidColorBrush(Color.FromArgb(40, 239, 68, 68));
            SyncBadgeText.Foreground = _syncService.LastError is null
                ? new SolidColorBrush(Color.FromRgb(74, 222, 128))
                : new SolidColorBrush(Color.FromRgb(248, 113, 113));

            if (!string.IsNullOrWhiteSpace(_syncService.LastError))
            {
                SyncBadgeBorder.ToolTip = _syncService.LastError;
                SyncErrorText.Text = _syncService.LastError;
                SyncErrorBanner.Visibility = Visibility.Visible;
                bool looksLikeDisabledApi =
                    _syncService.LastError.Contains("403", StringComparison.OrdinalIgnoreCase) ||
                    _syncService.LastError.Contains("disabled", StringComparison.OrdinalIgnoreCase) ||
                    _syncService.LastError.Contains("not been used", StringComparison.OrdinalIgnoreCase);
                EnableTasksApiBtn.Visibility = looksLikeDisabledApi ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                SyncBadgeBorder.ToolTip = null;
                SyncErrorBanner.Visibility = Visibility.Collapsed;
                EnableTasksApiBtn.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            AccountStatusText.Text = "Local mode • Sign in to Google Tasks in Settings";
            SyncBadgeText.Text = "Local";
            SyncBadgeBorder.Background = new SolidColorBrush(Color.FromArgb(34, 100, 116, 139));
            SyncBadgeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
            SyncBadgeBorder.ToolTip = null;
            SyncErrorBanner.Visibility = Visibility.Collapsed;
            EnableTasksApiBtn.Visibility = Visibility.Collapsed;
            TaskListComboBox.Visibility = Visibility.Collapsed;
        }
    }

    private async Task LoadListsAndSyncAsync()
    {
        if (_isSyncing || !_syncService.IsSignedIn)
        {
            return;
        }

        try
        {
            IReadOnlyList<GoogleTaskList> lists = await _syncService.GetTaskListsAsync();
            _isUpdatingLists = true;
            try
            {
                TaskListComboBox.ItemsSource = lists;
                TaskListComboBox.DisplayMemberPath = nameof(GoogleTaskList.Title);
                if (lists.Count > 0)
                {
                    GoogleTaskList selected = lists.FirstOrDefault(l =>
                        string.Equals(l.Id, _settings.GoogleDefaultTaskListId, StringComparison.Ordinal))
                        ?? lists[0];
                    TaskListComboBox.SelectedItem = selected;
                    TaskListComboBox.Visibility = Visibility.Visible;
                }
                else
                {
                    TaskListComboBox.Visibility = Visibility.Collapsed;
                }
            }
            finally
            {
                _isUpdatingLists = false;
            }
        }
        catch
        {
            // SyncAsync below will surface any connection error.
        }

        await SyncAndReloadAsync();
    }

    private async Task OnTaskListChangedAsync()
    {
        if (_isUpdatingLists || TaskListComboBox.SelectedItem is not GoogleTaskList list)
        {
            return;
        }

        _settings.GoogleDefaultTaskListId = list.Id;
        _settings.GoogleDefaultTaskListTitle = list.Title;
        try
        {
            AppSettingsStore.Save(_settings);
        }
        catch
        {
            // Ignore settings write errors.
        }

        await SyncAndReloadAsync();
    }

    private async Task SyncAndReloadAsync()
    {
        if (_isSyncing)
        {
            return;
        }

        if (!_syncService.IsSignedIn)
        {
            RenderTasks();
            return;
        }

        _isSyncing = true;
        RefreshBtn.IsEnabled = false;
        RefreshAuthHeader();

        try
        {
            string? selectedListId = (TaskListComboBox.SelectedItem as GoogleTaskList)?.Id
                                     ?? _settings.GoogleDefaultTaskListId;
            await _syncService.SyncAsync(selectedListId);
            _pinnedManager.SyncWithStore();
        }
        finally
        {
            _isSyncing = false;
            RefreshBtn.IsEnabled = true;
            RefreshAuthHeader();
            RenderTasks();
        }
    }

    private async Task AddNewTaskAsync()
    {
        string title = NewTitleBox.Text.Trim();
        if (string.IsNullOrEmpty(title))
        {
            NewTitleBox.Focus();
            return;
        }

        DateTimeOffset? remindAt = ResolvePresetReminder(
            ReminderPresetCombo.SelectedItem as string,
            CustomTimeBox.Text);

        string notes = NewNotesBox.Text.Trim();
        string? listId = (TaskListComboBox.SelectedItem as GoogleTaskList)?.Id ?? _settings.GoogleDefaultTaskListId;

        AddTaskBtn.IsEnabled = false;
        try
        {
            await _syncService.AddTaskAsync(title, notes, remindAt, listId);
            NewTitleBox.Text = string.Empty;
            NewNotesBox.Text = string.Empty;
            ReminderPresetCombo.SelectedIndex = 0;
            RenderTasks();
            RefreshAuthHeader();
        }
        finally
        {
            AddTaskBtn.IsEnabled = true;
        }
    }

    private void RenderTasks()
    {
        _countdownBadges.Clear();
        ActiveTasksHost.Children.Clear();
        CompletedTasksHost.Children.Clear();

        IReadOnlyList<StickyTaskItem> all = _store.Load();
        string? activeListFilter = _syncService.IsSignedIn
            ? ((TaskListComboBox.SelectedItem as GoogleTaskList)?.Id ?? _settings.GoogleDefaultTaskListId)
            : null;

        List<StickyTaskItem> scoped = all
            .Where(t => string.IsNullOrEmpty(activeListFilter) ||
                        string.IsNullOrEmpty(t.GoogleTaskListId) ||
                        string.Equals(t.GoogleTaskListId, activeListFilter, StringComparison.Ordinal))
            .ToList();

        List<StickyTaskItem> active = scoped
            .Where(t => !t.IsCompleted)
            .OrderByDescending(t => t.IsPinned)
            .ThenBy(t => t.RemindAtUtc ?? DateTimeOffset.MaxValue)
            .ThenByDescending(t => t.UpdatedUtc)
            .ToList();

        List<StickyTaskItem> completed = scoped
            .Where(t => t.IsCompleted)
            .OrderByDescending(t => t.UpdatedUtc)
            .ToList();

        foreach (StickyTaskItem item in active)
        {
            ActiveTasksHost.Children.Add(BuildTaskCard(item));
        }

        EmptyStateText.Visibility = active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (completed.Count > 0)
        {
            CompletedSection.Visibility = Visibility.Visible;
            ToggleCompletedBtn.Content = _showCompleted
                ? $"Completed ({completed.Count}) ▾"
                : $"Completed ({completed.Count}) ▸";

            if (_showCompleted)
            {
                CompletedTasksHost.Visibility = Visibility.Visible;
                foreach (StickyTaskItem item in completed)
                {
                    CompletedTasksHost.Children.Add(BuildTaskCard(item));
                }
            }
            else
            {
                CompletedTasksHost.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            CompletedSection.Visibility = Visibility.Collapsed;
        }

        RefreshCountdownLabels();
    }

    private UIElement BuildTaskCard(StickyTaskItem item)
    {
        var card = new Border
        {
            Background = (Brush)FindResource("CardBrush"),
            BorderBrush = item.IsPinned
                ? new SolidColorBrush(Color.FromArgb(140, 245, 158, 11))
                : (Brush)FindResource("BorderHairlineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 9, 10, 9),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var outerStack = new StackPanel();
        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Complete toggle circle
        var checkBtn = new Button
        {
            Width = 22,
            Height = 22,
            Margin = new Thickness(0, 1, 10, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Cursor = Cursors.Hand,
            ToolTip = item.IsCompleted ? "Mark incomplete" : "Mark done",
            Background = item.IsCompleted ? new SolidColorBrush(Color.FromRgb(34, 197, 94)) : Brushes.Transparent,
            BorderBrush = item.IsCompleted
                ? new SolidColorBrush(Color.FromRgb(34, 197, 94))
                : new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            BorderThickness = new Thickness(1.5),
            Content = item.IsCompleted ? "\uE73E" : string.Empty,
            FontFamily = (FontFamily)FindResource("DeckGlyphFontFamily"),
            FontSize = 11,
            Foreground = Brushes.White
        };
        var checkTemplate = new ControlTemplate(typeof(Button));
        var bdFactory = new FrameworkElementFactory(typeof(Border));
        bdFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        bdFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        bdFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        bdFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        cpFactory.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cpFactory.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bdFactory.AppendChild(cpFactory);
        checkTemplate.VisualTree = bdFactory;
        checkBtn.Template = checkTemplate;
        checkBtn.Click += async (_, _) =>
        {
            await _syncService.SetCompletedAsync(item.LocalId, !item.IsCompleted);
            _pinnedManager.SyncWithStore();
            RenderTasks();
            RefreshAuthHeader();
        };
        Grid.SetColumn(checkBtn, 0);

        // Text + reminder badge
        var textCol = new StackPanel();
        var titleBlock = new TextBlock
        {
            Text = item.Title,
            FontFamily = (FontFamily)FindResource("DeckFontFamily"),
            FontSize = 13,
            FontWeight = item.IsCompleted ? FontWeights.Normal : FontWeights.SemiBold,
            Foreground = item.IsCompleted
                ? (Brush)FindResource("TextMutedBrush")
                : (Brush)FindResource("TextPrimaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            TextDecorations = item.IsCompleted ? TextDecorations.Strikethrough : null
        };
        textCol.Children.Add(titleBlock);

        if (!string.IsNullOrWhiteSpace(item.Notes))
        {
            textCol.Children.Add(new TextBlock
            {
                Text = item.Notes,
                FontFamily = (FontFamily)FindResource("DeckFontFamily"),
                FontSize = 11.5,
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        if (item.RemindAtUtc.HasValue && !item.IsCompleted)
        {
            var bellGlyph = new TextBlock
            {
                Text = "\uEA8F",
                FontFamily = (FontFamily)FindResource("DeckGlyphFontFamily"),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };

            var countdownLabel = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("DeckMonoFontFamily"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36)),
                VerticalAlignment = VerticalAlignment.Center
            };
            _countdownBadges[item.LocalId] = (bellGlyph, countdownLabel);

            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal };
            badgeRow.Children.Add(bellGlyph);
            badgeRow.Children.Add(countdownLabel);

            var badge = new Border
            {
                Margin = new Thickness(0, 6, 0, 0),
                Padding = new Thickness(8, 3, 8, 3),
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromArgb(30, 245, 158, 11)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 245, 158, 11)),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = badgeRow
            };
            textCol.Children.Add(badge);
        }

        Grid.SetColumn(textCol, 1);

        // Action icons (Reminder, Pin, Delete)
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6, -2, 0, 0)
        };

        if (!item.IsCompleted)
        {
            var bellBtn = new Button
            {
                Style = (Style)FindResource("DeckIconButtonStyle"),
                Width = 26,
                Height = 26,
                Content = "\uEA8F",
                ToolTip = "Set / test reminder",
                Foreground = item.RemindAtUtc.HasValue
                    ? new SolidColorBrush(Color.FromRgb(251, 191, 36))
                    : (Brush)FindResource("TextSecondaryBrush")
            };
            bellBtn.Click += (_, _) =>
            {
                _expandedReminderTaskId = _expandedReminderTaskId == item.LocalId ? null : item.LocalId;
                RenderTasks();
            };
            actions.Children.Add(bellBtn);

            var pinBtn = new Button
            {
                Style = (Style)FindResource("DeckIconButtonStyle"),
                Width = 26,
                Height = 26,
                Content = "\uE718",
                ToolTip = item.IsPinned ? "Unpin from screen" : "Pin floating note to screen",
                Foreground = item.IsPinned
                    ? new SolidColorBrush(Color.FromRgb(251, 191, 36))
                    : (Brush)FindResource("TextSecondaryBrush")
            };
            pinBtn.Click += (_, _) =>
            {
                _store.SetPinned(item.LocalId, !item.IsPinned);
                _pinnedManager.SyncWithStore();
                RenderTasks();
            };
            actions.Children.Add(pinBtn);
        }

        var delBtn = new Button
        {
            Style = (Style)FindResource("DeckIconButtonStyle"),
            Width = 26,
            Height = 26,
            Content = "\uE74D",
            ToolTip = "Delete task"
        };
        delBtn.Click += async (_, _) =>
        {
            await _syncService.DeleteTaskAsync(item.LocalId);
            _pinnedManager.SyncWithStore();
            RenderTasks();
            RefreshAuthHeader();
        };
        actions.Children.Add(delBtn);

        Grid.SetColumn(actions, 2);

        topRow.Children.Add(checkBtn);
        topRow.Children.Add(textCol);
        topRow.Children.Add(actions);
        outerStack.Children.Add(topRow);

        // Inline reminder editor when bell is toggled
        if (_expandedReminderTaskId == item.LocalId && !item.IsCompleted)
        {
            outerStack.Children.Add(BuildInlineReminderEditor(item));
        }

        card.Child = outerStack;
        return card;
    }

    private UIElement BuildInlineReminderEditor(StickyTaskItem item)
    {
        var bar = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(32, 8, 0, 0)
        };

        void SetRel(TimeSpan span)
        {
            _store.SetReminder(item.LocalId, DateTimeOffset.UtcNow.Add(span));
            _expandedReminderTaskId = null;
            _pinnedManager.SyncWithStore();
            RenderTasks();
        }

        Button QuickBtn(string label, Action onClick)
        {
            var b = new Button
            {
                Style = (Style)FindResource("DeckGhostButtonStyle"),
                Content = label,
                FontSize = 11,
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 5, 4)
            };
            b.Click += (_, _) => onClick();
            return b;
        }

        bar.Children.Add(QuickBtn("+15m", () => SetRel(TimeSpan.FromMinutes(15))));
        bar.Children.Add(QuickBtn("+1h", () => SetRel(TimeSpan.FromHours(1))));

        var timeBox = new TextBox
        {
            Style = (Style)FindResource("DeckTextBoxStyle"),
            Width = 64,
            FontFamily = (FontFamily)FindResource("DeckMonoFontFamily"),
            FontSize = 11.5,
            Padding = new Thickness(6, 3, 6, 3),
            Tag = "HH:mm",
            Text = item.RemindAtUtc?.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)
                   ?? DateTime.Now.AddMinutes(30).ToString("HH:mm", CultureInfo.InvariantCulture),
            Margin = new Thickness(0, 0, 5, 4)
        };
        bar.Children.Add(timeBox);

        bar.Children.Add(QuickBtn("Set", () =>
        {
            DateTimeOffset? parsed = ParseLocalTimeTodayOrTomorrow(timeBox.Text);
            if (parsed.HasValue)
            {
                _store.SetReminder(item.LocalId, parsed.Value);
                _expandedReminderTaskId = null;
                _pinnedManager.SyncWithStore();
                RenderTasks();
            }
        }));

        bar.Children.Add(QuickBtn("Notify Now", () =>
        {
            _expandedReminderTaskId = null;
            _triggerImmediateReminder(item);
        }));

        if (item.RemindAtUtc.HasValue)
        {
            bar.Children.Add(QuickBtn("Clear", () =>
            {
                _store.SetReminder(item.LocalId, null);
                _expandedReminderTaskId = null;
                _pinnedManager.SyncWithStore();
                RenderTasks();
            }));
        }

        return bar;
    }

    private void RefreshCountdownLabels()
    {
        if (_countdownBadges.Count == 0)
        {
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        IReadOnlyList<StickyTaskItem> items = _store.Load();
        foreach (StickyTaskItem item in items)
        {
            if (item.RemindAtUtc.HasValue && _countdownBadges.TryGetValue(item.LocalId, out var pair))
            {
                Brush color = item.RemindAtUtc.Value <= now
                    ? new SolidColorBrush(Color.FromRgb(248, 113, 113))
                    : new SolidColorBrush(Color.FromRgb(251, 191, 36));
                pair.Label.Text = ReminderScheduler.FormatCountdown(item.RemindAtUtc, now);
                pair.Label.Foreground = color;
                pair.Icon.Foreground = color;
            }
        }
    }

    private static DateTimeOffset? ResolvePresetReminder(string? preset, string? customTimeText)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        return preset switch
        {
            "In 15 min" => DateTimeOffset.UtcNow.AddMinutes(15),
            "In 30 min" => DateTimeOffset.UtcNow.AddMinutes(30),
            "In 1 hour" => DateTimeOffset.UtcNow.AddHours(1),
            "Today 17:00" => new DateTimeOffset(now.Year, now.Month, now.Day, 17, 0, 0, now.Offset)
                .LetOrNextDay(now).ToUniversalTime(),
            "Tomorrow 09:00" => new DateTimeOffset(now.Year, now.Month, now.Day, 9, 0, 0, now.Offset)
                .AddDays(1).ToUniversalTime(),
            "Custom (HH:mm)" => ParseLocalTimeTodayOrTomorrow(customTimeText),
            _ => null
        };
    }

    private static DateTimeOffset? ParseLocalTimeTodayOrTomorrow(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!TimeOnly.TryParseExact(raw.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly time))
        {
            return null;
        }

        DateTimeOffset now = DateTimeOffset.Now;
        var candidate = new DateTimeOffset(now.Year, now.Month, now.Day, time.Hour, time.Minute, 0, now.Offset);
        if (candidate <= now)
        {
            candidate = candidate.AddDays(1);
        }
        return candidate.ToUniversalTime();
    }
}

internal static class DateTimeOffsetExtensions
{
    public static DateTimeOffset LetOrNextDay(this DateTimeOffset candidate, DateTimeOffset now) =>
        candidate <= now ? candidate.AddDays(1) : candidate;
}
