using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using LaunchDeck.Core.GoogleTasks;
using LaunchDeck.Core.StickyTasks;
using LaunchDeck.Core.System;
using LaunchDeck.UI.Services;
using Microsoft.Win32;

namespace LaunchDeck.UI.Panels;

public partial class SettingsPanel : DeckPanelWindow
{
    private static readonly string[] AutoSyncOptions = ["Off", "5 min", "15 min", "30 min"];

    private readonly GitHubReleaseUpdater _updater;
    private readonly StartupRegistrationService _startupService;
    private readonly DesktopShortcutService _shortcutService;
    private readonly AppSettings _settings;
    private readonly string _manifestPath;
    private readonly Func<string, (bool Success, string Message)> _applyHotkey;
    private readonly Action _resetFabPosition;
    private readonly Action<bool> _setUpdateBadge;
    private readonly Action _requestShutdown;
    private readonly SecureTokenStore _tokenStore;
    private readonly GoogleOAuthService _oauthService;
    private readonly GoogleTasksSyncService _syncService;
    private readonly FlowCoordinator? _coordinator;
    private readonly Action? _onGoogleAuthChanged;

    private ReleaseInfo? _latestRelease;
    private CancellationTokenSource? _downloadCts;
    private CancellationTokenSource? _oauthCts;
    private bool _isInitializing;
    private bool _isDownloading;

    public SettingsPanel(
        GitHubReleaseUpdater updater,
        StartupRegistrationService startupService,
        DesktopShortcutService shortcutService,
        AppSettings settings,
        string manifestPath,
        Func<string, (bool Success, string Message)> applyHotkey,
        Action resetFabPosition,
        Action<bool> setUpdateBadge,
        Action requestShutdown,
        SecureTokenStore tokenStore,
        GoogleOAuthService oauthService,
        GoogleTasksSyncService syncService,
        FlowCoordinator? coordinator = null,
        Action? onGoogleAuthChanged = null)
    {
        _updater = updater;
        _startupService = startupService;
        _shortcutService = shortcutService;
        _settings = settings;
        _manifestPath = manifestPath;
        _applyHotkey = applyHotkey;
        _resetFabPosition = resetFabPosition;
        _setUpdateBadge = setUpdateBadge;
        _requestShutdown = requestShutdown;
        _tokenStore = tokenStore;
        _oauthService = oauthService;
        _syncService = syncService;
        _coordinator = coordinator;
        _onGoogleAuthChanged = onGoogleAuthChanged;

        InitializeComponent();

        CurrentVersionBadge.Text = $"v{GetCurrentVersion().ToString(3)}";
        PopulateControls();
        WireEvents();
    }

    public static Version GetCurrentVersion()
    {
        Version? asmVer = Assembly.GetExecutingAssembly().GetName().Version;
        return asmVer is null
            ? new Version(2, 0, 0)
            : GitHubReleaseUpdater.NormalizeVersion(asmVer);
    }

    public void ApplyBackgroundCheckResult(UpdateCheckResult result)
    {
        if (_isDownloading)
        {
            return;
        }
        ApplyCheckResultToUi(result);
    }

    private void PopulateControls()
    {
        _isInitializing = true;
        try
        {
            AutoStartupToggle.IsChecked = _startupService.IsEnabled();
            UpdateStartupSubtitle();
            RefreshShortcutStatus();

            CheckOnStartupToggle.IsChecked = _settings.CheckUpdatesOnStartup;

            HotkeyComboBox.ItemsSource = AppSettingsStore.HotkeyPresets;
            HotkeyComboBox.SelectedItem = AppSettingsStore.HotkeyPresets.Contains(_settings.HotkeyPreset)
                ? _settings.HotkeyPreset
                : AppSettingsStore.HotkeyPresets[0];

            GoogleAutoSyncComboBox.ItemsSource = AutoSyncOptions;
            GoogleAutoSyncComboBox.SelectedItem = _settings.GoogleAutoSyncMinutes switch
            {
                0 => "Off",
                15 => "15 min",
                30 => "30 min",
                _ => "5 min"
            };
            ReminderSoundToggle.IsChecked = _settings.ReminderSoundEnabled;
            RefreshGoogleTasksUi();
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private void WireEvents()
    {
        OpenReleasesBtn.Click += (_, _) => OpenUrl(GitHubReleaseUpdater.ReleasesPageUrl);
        CheckUpdateBtn.Click += async (_, _) => await CheckForUpdatesAsync();
        GitUpdateBtn.Click += (_, _) => LaunchGitUpdateScript();
        InstallUpdateBtn.Click += async (_, _) => await DownloadAndInstallUpdateAsync();

        OpenGoogleCloudBtn.Click += (_, _) => OpenUrl("https://console.cloud.google.com/apis/credentials");
        ImportClientJsonBtn.Click += (_, _) => ImportClientSecretJson();
        SaveOAuthClientBtn.Click += (_, _) => SaveManualOAuthClient();
        GoogleSignInBtn.Click += async (_, _) => await SignInGoogleAsync();
        GoogleSignOutBtn.Click += async (_, _) => await SignOutGoogleAsync();
        GoogleTaskListComboBox.SelectionChanged += (_, _) => OnGoogleDefaultListChanged();
        GoogleAutoSyncComboBox.SelectionChanged += (_, _) => OnGoogleAutoSyncChanged();
        ReminderSoundToggle.Checked += (_, _) => SaveReminderSound(true);
        ReminderSoundToggle.Unchecked += (_, _) => SaveReminderSound(false);

        AutoStartupToggle.Checked += (_, _) => SetAutoStartup(true);
        AutoStartupToggle.Unchecked += (_, _) => SetAutoStartup(false);

        CreateShortcutBtn.Click += (_, _) => CreateDesktopShortcut();
        RemoveShortcutBtn.Click += (_, _) => RemoveDesktopShortcut();

        CheckOnStartupToggle.Checked += (_, _) => SaveCheckOnStartup(true);
        CheckOnStartupToggle.Unchecked += (_, _) => SaveCheckOnStartup(false);

        HotkeyComboBox.SelectionChanged += (_, _) => OnHotkeyChanged();

        ResetFabBtn.Click += (_, _) =>
        {
            _resetFabPosition();
            HotkeyStatusText.Text = "FAB position reset to bottom-right.";
        };

        OpenDataFolderBtn.Click += (_, _) => OpenFolder(Path.GetDirectoryName(AppSettingsStore.DefaultPath) ?? string.Empty);
        OpenManifestBtn.Click += (_, _) => OpenManifest();

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                RefreshShortcutStatus();
                _isInitializing = true;
                try
                {
                    AutoStartupToggle.IsChecked = _startupService.IsEnabled();
                    UpdateStartupSubtitle();
                    RefreshGoogleTasksUi();
                }
                finally
                {
                    _isInitializing = false;
                }
                if (_syncService.IsSignedIn)
                {
                    _ = LoadGoogleTaskListsForSettingsAsync();
                }
            }
        };
    }

    private void RefreshGoogleTasksUi()
    {
        GoogleOAuthClientConfig? cfg = _tokenStore.LoadClientConfig();
        if (cfg is not null)
        {
            GoogleClientIdBox.Text = cfg.ClientId;
            GoogleClientSecretBox.Text = cfg.ClientSecret ?? string.Empty;
            ClientConfigStatusText.Text = "OAuth client saved (DPAPI encrypted)";
            OAuthSetupExpander.IsExpanded = false;
        }
        else
        {
            ClientConfigStatusText.Text = "No client configured yet";
            OAuthSetupExpander.IsExpanded = true;
        }

        GoogleAuthToken? token = _tokenStore.LoadToken();
        if (token is not null)
        {
            GoogleConnectedBadge.Visibility = Visibility.Visible;
            GoogleAccountText.Text = string.IsNullOrWhiteSpace(token.Email) ? "Google Account Connected" : token.Email;
            GoogleStatusText.Text = !string.IsNullOrWhiteSpace(_syncService.LastError)
                ? $"Sync error: {_syncService.LastError}"
                : _syncService.LastSyncUtc.HasValue
                    ? $"Last synced {_syncService.LastSyncUtc.Value.ToLocalTime():HH:mm}"
                    : "Ready to sync Sticky Tasks";
            GoogleSignInBtn.Visibility = Visibility.Collapsed;
            GoogleSignOutBtn.Visibility = Visibility.Visible;
            GoogleDefaultListRow.Visibility = Visibility.Visible;
        }
        else
        {
            GoogleConnectedBadge.Visibility = Visibility.Collapsed;
            GoogleAccountText.Text = "Not signed in (local sticky tasks active)";
            GoogleStatusText.Text = cfg is not null
                ? "Click Sign in with Google to connect your Tasks."
                : "Import client_secret.json or enter a Desktop OAuth Client ID first.";
            GoogleSignInBtn.Visibility = Visibility.Visible;
            GoogleSignOutBtn.Visibility = Visibility.Collapsed;
            GoogleDefaultListRow.Visibility = Visibility.Collapsed;
        }
    }

    private async Task LoadGoogleTaskListsForSettingsAsync()
    {
        try
        {
            IReadOnlyList<GoogleTaskList> lists = await _syncService.GetTaskListsAsync();
            _isInitializing = true;
            try
            {
                GoogleTaskListComboBox.ItemsSource = lists;
                GoogleTaskListComboBox.DisplayMemberPath = nameof(GoogleTaskList.Title);
                if (lists.Count > 0)
                {
                    GoogleTaskListComboBox.SelectedItem = lists.FirstOrDefault(l =>
                        string.Equals(l.Id, _settings.GoogleDefaultTaskListId, StringComparison.Ordinal))
                        ?? lists[0];
                }
            }
            finally
            {
                _isInitializing = false;
            }
        }
        catch
        {
            // Keep existing selection on transient network failure.
        }
    }

    private void ImportClientSecretJson()
    {
        _coordinator?.BeginModalOperation();
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select Google OAuth client_secret.json",
                Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            string json = File.ReadAllText(dialog.FileName);
            if (!GoogleOAuthClientConfig.TryParseClientSecretJson(json, out GoogleOAuthClientConfig? cfg, out string? error) || cfg is null)
            {
                GoogleStatusText.Text = $"Invalid client JSON: {error}";
                return;
            }

            _tokenStore.SaveClientConfig(cfg);
            RefreshGoogleTasksUi();
            GoogleStatusText.Text = "Client configuration imported. Click Sign in with Google.";
        }
        catch (Exception ex)
        {
            GoogleStatusText.Text = $"Import failed: {ex.Message}";
        }
        finally
        {
            _coordinator?.EndModalOperation();
        }
    }

    private void SaveManualOAuthClient()
    {
        string clientId = GoogleClientIdBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(clientId))
        {
            GoogleStatusText.Text = "Please enter a Google OAuth Client ID.";
            return;
        }

        string? secret = string.IsNullOrWhiteSpace(GoogleClientSecretBox.Text)
            ? null
            : GoogleClientSecretBox.Text.Trim();

        _tokenStore.SaveClientConfig(new GoogleOAuthClientConfig(clientId, secret));
        RefreshGoogleTasksUi();
        GoogleStatusText.Text = "OAuth Client saved securely. Click Sign in with Google.";
    }

    private async Task SignInGoogleAsync()
    {
        GoogleOAuthClientConfig? cfg = _tokenStore.LoadClientConfig();
        if (cfg is null)
        {
            string typedId = GoogleClientIdBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(typedId))
            {
                string? secret = string.IsNullOrWhiteSpace(GoogleClientSecretBox.Text)
                    ? null
                    : GoogleClientSecretBox.Text.Trim();
                cfg = new GoogleOAuthClientConfig(typedId, secret);
                _tokenStore.SaveClientConfig(cfg);
            }
        }

        if (cfg is null)
        {
            OAuthSetupExpander.IsExpanded = true;
            GoogleStatusText.Text = "Configure your Google Desktop OAuth Client ID first.";
            return;
        }

        _oauthCts?.Cancel();
        _oauthCts?.Dispose();
        _oauthCts = new CancellationTokenSource();

        GoogleSignInBtn.IsEnabled = false;
        GoogleStatusText.Text = "Opening browser for Google Sign-In...";
        _coordinator?.BeginModalOperation();

        try
        {
            await _oauthService.SignInAsync(cfg, _oauthCts.Token);
            RefreshGoogleTasksUi();
            await LoadGoogleTaskListsForSettingsAsync();
            await _syncService.SyncAsync();
            _onGoogleAuthChanged?.Invoke();
        }
        catch (OperationCanceledException)
        {
            GoogleStatusText.Text = "Google sign-in cancelled.";
        }
        catch (Exception ex)
        {
            GoogleStatusText.Text = $"Sign-in failed: {ex.Message}";
        }
        finally
        {
            _coordinator?.EndModalOperation();
            GoogleSignInBtn.IsEnabled = true;
        }
    }

    private async Task SignOutGoogleAsync()
    {
        GoogleSignOutBtn.IsEnabled = false;
        try
        {
            await _oauthService.SignOutAsync();
            RefreshGoogleTasksUi();
            _onGoogleAuthChanged?.Invoke();
        }
        finally
        {
            GoogleSignOutBtn.IsEnabled = true;
        }
    }

    private void OnGoogleDefaultListChanged()
    {
        if (_isInitializing || GoogleTaskListComboBox.SelectedItem is not GoogleTaskList list)
        {
            return;
        }

        _settings.GoogleDefaultTaskListId = list.Id;
        _settings.GoogleDefaultTaskListTitle = list.Title;
        TrySaveSettings();
        _onGoogleAuthChanged?.Invoke();
    }

    private void OnGoogleAutoSyncChanged()
    {
        if (_isInitializing || GoogleAutoSyncComboBox.SelectedItem is not string choice)
        {
            return;
        }

        _settings.GoogleAutoSyncMinutes = choice switch
        {
            "Off" => 0,
            "15 min" => 15,
            "30 min" => 30,
            _ => 5
        };
        TrySaveSettings();
        _onGoogleAuthChanged?.Invoke();
    }

    private void SaveReminderSound(bool enabled)
    {
        if (_isInitializing)
        {
            return;
        }
        _settings.ReminderSoundEnabled = enabled;
        TrySaveSettings();
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_isDownloading)
        {
            return;
        }

        CheckUpdateBtn.IsEnabled = false;
        InstallUpdateBtn.IsEnabled = false;
        UpdateStatusText.Text = "Checking GitHub Releases...";
        UpdateProgressStageText.Text = "Checking...";
        UpdateProgressDetailText.Text = string.Empty;
        UpdateProgressBar.IsIndeterminate = true;

        try
        {
            UpdateCheckResult result = await _updater.CheckForUpdatesAsync(GetCurrentVersion());
            _settings.LastUpdateCheckUtc = DateTime.UtcNow.ToString("O");
            TrySaveSettings();
            ApplyCheckResultToUi(result);
        }
        finally
        {
            UpdateProgressBar.IsIndeterminate = false;
            CheckUpdateBtn.IsEnabled = true;
        }
    }

    private void ApplyCheckResultToUi(UpdateCheckResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
        {
            UpdateStatusText.Text = result.ErrorMessage;
            UpdateProgressStageText.Text = "Check failed";
            UpdateProgressDetailText.Text = string.Empty;
            UpdateProgressBar.Value = 0;
            InstallUpdateBtn.IsEnabled = false;
            ReleaseNotesBox.Visibility = Visibility.Collapsed;
            _setUpdateBadge(false);
            return;
        }

        _latestRelease = result.LatestRelease;
        if (result.IsUpdateAvailable && result.LatestRelease is not null)
        {
            _setUpdateBadge(true);
            string tag = result.LatestRelease.TagName;
            if (result.LatestRelease.PreferredAsset is { } asset)
            {
                double sizeMb = asset.SizeBytes / (1024.0 * 1024.0);
                UpdateStatusText.Text = $"New release available: {tag} ({asset.Name}, {sizeMb:F1} MB)";
                UpdateProgressStageText.Text = $"Update ready to download ({tag})";
                UpdateProgressDetailText.Text = "0%";
                UpdateProgressBar.Value = 0;
                InstallUpdateBtn.IsEnabled = true;
            }
            else
            {
                UpdateStatusText.Text = $"Release {tag} is available, but no Windows asset was attached.";
                UpdateProgressStageText.Text = "Open GitHub Releases to download";
                UpdateProgressDetailText.Text = string.Empty;
                InstallUpdateBtn.IsEnabled = false;
            }

            if (!string.IsNullOrWhiteSpace(result.LatestRelease.Body))
            {
                ReleaseNotesText.Text = result.LatestRelease.Body.Trim();
                ReleaseNotesBox.Visibility = Visibility.Visible;
            }
            else
            {
                ReleaseNotesBox.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            _setUpdateBadge(false);
            string latestTag = result.LatestRelease?.TagName ?? $"v{result.CurrentVersion.ToString(3)}";
            UpdateStatusText.Text = $"You are up to date (latest: {latestTag}).";
            UpdateProgressStageText.Text = "Up to date";
            UpdateProgressDetailText.Text = "100%";
            UpdateProgressBar.Value = 100;
            InstallUpdateBtn.IsEnabled = false;
            ReleaseNotesBox.Visibility = Visibility.Collapsed;
        }
    }

    private async Task DownloadAndInstallUpdateAsync()
    {
        if (_isDownloading)
        {
            _downloadCts?.Cancel();
            return;
        }

        if (_latestRelease?.PreferredAsset is not { } asset)
        {
            return;
        }

        _isDownloading = true;
        _downloadCts = new CancellationTokenSource();
        CheckUpdateBtn.IsEnabled = false;
        InstallUpdateBtn.Content = "Cancel";
        UpdateProgressBar.IsIndeterminate = false;
        UpdateProgressBar.Value = 0;
        UpdateStatusText.Text = $"Downloading {asset.Name}...";

        var progress = new Progress<UpdateDownloadProgress>(p =>
        {
            UpdateProgressBar.Value = p.Percent;
            UpdateProgressStageText.Text = $"{p.Stage}...";
            if (p.TotalBytes is > 0)
            {
                double recMb = p.BytesReceived / (1024.0 * 1024.0);
                double totMb = p.TotalBytes.Value / (1024.0 * 1024.0);
                UpdateProgressDetailText.Text = $"{p.Percent:F0}% ({recMb:F1} / {totMb:F1} MB)";
            }
            else
            {
                UpdateProgressDetailText.Text = $"{p.Percent:F0}%";
            }
        });

        try
        {
            string stagedExe = await _updater.DownloadAndStageUpdateAsync(asset, progress, _downloadCts.Token);
            UpdateProgressBar.Value = 100;
            UpdateProgressStageText.Text = "Update staged";
            UpdateProgressDetailText.Text = "100%";

            if (_updater.TryLaunchSelfUpdate(stagedExe, out string msg))
            {
                UpdateStatusText.Text = msg;
                await Task.Delay(350);
                _requestShutdown();
            }
            else
            {
                UpdateStatusText.Text = msg;
                OpenFolder(Path.GetDirectoryName(stagedExe) ?? string.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            UpdateStatusText.Text = "Update download cancelled.";
            UpdateProgressStageText.Text = "Cancelled";
            UpdateProgressDetailText.Text = string.Empty;
            UpdateProgressBar.Value = 0;
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"Update failed: {ex.Message}";
            UpdateProgressStageText.Text = "Update failed";
            UpdateProgressDetailText.Text = string.Empty;
        }
        finally
        {
            _isDownloading = false;
            _downloadCts?.Dispose();
            _downloadCts = null;
            CheckUpdateBtn.IsEnabled = true;
            InstallUpdateBtn.Content = "Update Now";
            InstallUpdateBtn.IsEnabled = _latestRelease?.PreferredAsset is not null;
        }
    }

    private void SetAutoStartup(bool enabled)
    {
        if (_isInitializing)
        {
            return;
        }

        try
        {
            _startupService.SetEnabled(enabled);
            UpdateStartupSubtitle();
        }
        catch (Exception ex)
        {
            _isInitializing = true;
            AutoStartupToggle.IsChecked = !enabled;
            _isInitializing = false;
            StartupSubtitleText.Text = ex.Message;
        }
    }

    private void UpdateStartupSubtitle()
    {
        StartupSubtitleText.Text = _startupService.IsEnabled()
            ? "Enabled in Windows Startup (HKCU Run)"
            : "Launch automatically when you sign in";
    }

    private void CreateDesktopShortcut()
    {
        try
        {
            string path = _shortcutService.CreateOrUpdateShortcut();
            RefreshShortcutStatus();
            ShortcutStatusText.Text = $"Shortcut ready: {path}";
        }
        catch (Exception ex)
        {
            ShortcutStatusText.Text = $"Failed to create shortcut: {ex.Message}";
        }
    }

    private void RemoveDesktopShortcut()
    {
        try
        {
            _shortcutService.RemoveShortcut();
            RefreshShortcutStatus();
        }
        catch (Exception ex)
        {
            ShortcutStatusText.Text = $"Failed to remove shortcut: {ex.Message}";
        }
    }

    private void RefreshShortcutStatus()
    {
        bool exists = _shortcutService.Exists();
        ShortcutStatusText.Text = exists
            ? $"Created at {_shortcutService.ShortcutPath}"
            : "Not created on Desktop";
        CreateShortcutBtn.Content = exists ? "Recreate Shortcut" : "Create Shortcut";
        RemoveShortcutBtn.Visibility = exists ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveCheckOnStartup(bool enabled)
    {
        if (_isInitializing)
        {
            return;
        }
        _settings.CheckUpdatesOnStartup = enabled;
        TrySaveSettings();
    }

    private void OnHotkeyChanged()
    {
        if (_isInitializing || HotkeyComboBox.SelectedItem is not string preset)
        {
            return;
        }

        _settings.HotkeyPreset = preset;
        TrySaveSettings();
        (_, string msg) = _applyHotkey(preset);
        HotkeyStatusText.Text = msg;
    }

    private void TrySaveSettings()
    {
        try
        {
            AppSettingsStore.Save(_settings);
        }
        catch
        {
            // Non-fatal preference persistence error.
        }
    }

    private void LaunchGitUpdateScript()
    {
        string repoRoot = Path.GetDirectoryName(_manifestPath) ?? Directory.GetCurrentDirectory();
        string scriptPath = Path.Combine(repoRoot, "scripts", "update-deck.ps1");
        if (!File.Exists(scriptPath))
        {
            UpdateStatusText.Text = "Update script not found (scripts/update-deck.ps1).";
            return;
        }

        string shell = ResolvePowerShellExecutable();
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = shell,
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -WaitForPid {Environment.ProcessId}",
                WorkingDirectory = repoRoot,
                UseShellExecute = true
            });
            UpdateStatusText.Text = "Launching update script (main)...";
            _requestShutdown();
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"Could not launch update script: {ex.Message}";
        }
    }

    private static string ResolvePowerShellExecutable()
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string pwsh = Path.Combine(dir.Trim(), "pwsh.exe");
                if (File.Exists(pwsh))
                {
                    return pwsh;
                }
            }
        }
        return "powershell.exe";
    }

    private void OpenManifest()
    {
        if (!File.Exists(_manifestPath))
        {
            UpdateStatusText.Text = $"works.json not found at {_manifestPath}";
            return;
        }
        OpenUrl(_manifestPath);
    }

    private static void OpenFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }
        Directory.CreateDirectory(folderPath);
        OpenUrl(folderPath);
    }

    private static void OpenUrl(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch errors.
        }
    }
}
