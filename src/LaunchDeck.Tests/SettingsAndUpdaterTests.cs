using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using LaunchDeck.Core.System;

namespace LaunchDeck.Tests;

public sealed class SettingsAndUpdaterTests
{
    [Fact]
    public void AppSettingsStore_RoundTripsAndFallsBackOnCorruptOrMissing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ld-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "settings.json");

        try
        {
            // Missing file returns defaults
            AppSettings missing = AppSettingsStore.Load(path);
            Assert.True(missing.CheckUpdatesOnStartup);
            Assert.Equal("Alt+W", missing.HotkeyPreset);

            // Round-trip save and load
            var custom = new AppSettings
            {
                CheckUpdatesOnStartup = false,
                HotkeyPreset = "Ctrl+Shift+L",
                LastUpdateCheckUtc = "2026-12-03T12:00:00Z"
            };
            AppSettingsStore.Save(custom, path);
            AppSettings loaded = AppSettingsStore.Load(path);
            Assert.False(loaded.CheckUpdatesOnStartup);
            Assert.Equal("Ctrl+Shift+L", loaded.HotkeyPreset);
            Assert.Equal("2026-12-03T12:00:00Z", loaded.LastUpdateCheckUtc);

            // Corrupt JSON falls back cleanly
            File.WriteAllText(path, "{ broken json !!!");
            AppSettings corrupt = AppSettingsStore.Load(path);
            Assert.True(corrupt.CheckUpdatesOnStartup);
            Assert.Equal("Alt+W", corrupt.HotkeyPreset);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("Alt+W", true, 0x0001u, 0x57u)]
    [InlineData("Ctrl+Shift+L", true, 0x0006u, 0x4Cu)]
    [InlineData("Alt+Space", true, 0x0001u, 0x20u)]
    [InlineData("Ctrl+Alt+D", true, 0x0003u, 0x44u)]
    [InlineData("Disabled", false, 0u, 0u)]
    public void TryParseHotkeyPreset_MapsExpectedWin32ModifiersAndKeys(
        string preset,
        bool expectedOk,
        uint expectedMods,
        uint expectedVk)
    {
        bool ok = AppSettingsStore.TryParseHotkeyPreset(preset, out uint mods, out uint vk);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedMods, mods);
        Assert.Equal(expectedVk, vk);
    }

    [Fact]
    public void StartupRegistrationService_TogglesRegistryEntryWithoutTouchingHostRegistry()
    {
        var fakeStore = new InMemoryRegistryStore();
        var service = new StartupRegistrationService(fakeStore, "LaunchDeckTest");

        Assert.False(service.IsEnabled());

        service.SetEnabled(true, @"C:\Apps\LaunchDeck\LaunchDeck.UI.exe");
        Assert.True(service.IsEnabled());
        Assert.Equal("\"C:\\Apps\\LaunchDeck\\LaunchDeck.UI.exe\"", service.GetRegisteredCommand());

        Assert.Throws<InvalidOperationException>(() =>
            service.SetEnabled(true, @"C:\Program Files\dotnet\dotnet.exe"));

        service.SetEnabled(false);
        Assert.False(service.IsEnabled());
        Assert.Null(service.GetRegisteredCommand());
    }

    [Fact]
    public void DesktopShortcutService_CreatesAndRemovesLnkFile()
    {
        string tempDesktop = Path.Combine(Path.GetTempPath(), $"ld-desktop-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDesktop);
        string dummyExe = Path.Combine(tempDesktop, "LaunchDeck.UI.exe");
        File.WriteAllBytes(dummyExe, [0x4D, 0x5A]);

        try
        {
            var svc = new DesktopShortcutService(tempDesktop, "LaunchDeck");
            Assert.False(svc.Exists());

            string lnkPath = svc.CreateOrUpdateShortcut(dummyExe);
            Assert.True(svc.Exists());
            Assert.True(File.Exists(lnkPath));
            Assert.True(new FileInfo(lnkPath).Length > 0);

            Assert.True(svc.RemoveShortcut());
            Assert.False(svc.Exists());
            Assert.False(svc.RemoveShortcut());
        }
        finally
        {
            Directory.Delete(tempDesktop, recursive: true);
        }
    }

    [Theory]
    [InlineData("v2.0.0", true, "2.0.0")]
    [InlineData("V2.1.3-beta.1", true, "2.1.3")]
    [InlineData("2.5", true, "2.5.0")]
    [InlineData("invalid-tag", false, "0.0.0")]
    public void TryParseTagVersion_ParsesGitHubReleaseTags(string tag, bool expectedOk, string expectedVersion)
    {
        bool ok = GitHubReleaseUpdater.TryParseTagVersion(tag, out Version parsed);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Equal(Version.Parse(expectedVersion), parsed);
        }
    }

    [Fact]
    public void SelectPreferredAsset_PrefersWinX64Zip()
    {
        ReleaseAssetInfo[] assets =
        [
            new("source.tar.gz", "https://example.com/src.tar.gz", 100),
            new("LaunchDeck-win-x64-portable.exe", "https://example.com/ld.exe", 200),
            new("LaunchDeck-v2.1.0-win-x64.zip", "https://example.com/ld.zip", 300)
        ];

        ReleaseAssetInfo? picked = GitHubReleaseUpdater.SelectPreferredAsset(assets);
        Assert.NotNull(picked);
        Assert.Equal("LaunchDeck-v2.1.0-win-x64.zip", picked!.Name);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_HandlesUpdateAvailableUpToDate404AndRateLimit()
    {
        string releaseJson = """
            {
              "tag_name": "v2.1.0",
              "name": "LaunchDeck v2.1.0",
              "html_url": "https://github.com/Thiraded/launchdeck/releases/tag/v2.1.0",
              "body": "Faster startup and settings panel",
              "assets": [
                {
                  "name": "LaunchDeck-v2.1.0-win-x64.zip",
                  "browser_download_url": "https://example.com/LaunchDeck-v2.1.0-win-x64.zip",
                  "size": 1024
                }
              ]
            }
            """;

        using var updateClient = new HttpClient(new StubHttpHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
            }));
        using var updater = new GitHubReleaseUpdater(updateClient);

        UpdateCheckResult newer = await updater.CheckForUpdatesAsync(new Version(2, 0, 0));
        Assert.True(newer.IsUpdateAvailable);
        Assert.Null(newer.ErrorMessage);
        Assert.Equal("v2.1.0", newer.LatestRelease?.TagName);
        Assert.Equal("LaunchDeck-v2.1.0-win-x64.zip", newer.LatestRelease?.PreferredAsset?.Name);

        UpdateCheckResult upToDate = await updater.CheckForUpdatesAsync(new Version(2, 1, 0));
        Assert.False(upToDate.IsUpdateAvailable);
        Assert.Null(upToDate.ErrorMessage);

        using var notFoundClient = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        using var notFoundUpdater = new GitHubReleaseUpdater(notFoundClient);
        UpdateCheckResult notFound = await notFoundUpdater.CheckForUpdatesAsync(new Version(2, 0, 0));
        Assert.False(notFound.IsUpdateAvailable);
        Assert.Contains("No releases", notFound.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        using var rateLimitClient = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage((HttpStatusCode)429)));
        using var rateLimitUpdater = new GitHubReleaseUpdater(rateLimitClient);
        UpdateCheckResult rateLimited = await rateLimitUpdater.CheckForUpdatesAsync(new Version(2, 0, 0));
        Assert.False(rateLimited.IsUpdateAvailable);
        Assert.Contains("rate limit", rateLimited.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadAndStageUpdateAsync_ReportsProgressAndExtractsExe()
    {
        byte[] zipBytes;
        using (var ms = new MemoryStream())
        {
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                ZipArchiveEntry entry = archive.CreateEntry("LaunchDeck.UI.exe");
                await using Stream entryStream = entry.Open();
                byte[] payload = Encoding.ASCII.GetBytes("MZ-STAGED-TEST-BINARY");
                await entryStream.WriteAsync(payload);
            }
            zipBytes = ms.ToArray();
        }

        using var client = new HttpClient(new StubHttpHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(zipBytes)
            };
            resp.Content.Headers.ContentLength = zipBytes.Length;
            return resp;
        }));
        using var updater = new GitHubReleaseUpdater(client);

        var reports = new List<UpdateDownloadProgress>();
        var progress = new SyncProgress<UpdateDownloadProgress>(reports.Add);
        var asset = new ReleaseAssetInfo("LaunchDeck-v2.1.0-win-x64.zip", "https://example.com/ld.zip", zipBytes.Length);

        string stagedExe = await updater.DownloadAndStageUpdateAsync(asset, progress);
        string? stagingDir = Path.GetDirectoryName(Path.GetDirectoryName(stagedExe));

        try
        {
            Assert.True(File.Exists(stagedExe));
            Assert.Equal("LaunchDeck.UI.exe", Path.GetFileName(stagedExe));
            Assert.Contains(reports, r => r.Stage == "Downloading");
            Assert.Contains(reports, r => r.Stage == "Extracting");
            Assert.Equal("Ready", reports[^1].Stage);
            Assert.Equal(100.0, reports[^1].Percent);
        }
        finally
        {
            if (!string.IsNullOrEmpty(stagingDir) && Directory.Exists(stagingDir))
            {
                Directory.Delete(stagingDir, recursive: true);
            }
        }
    }

    [Fact]
    public void BuildSelfUpdateScript_WaitsWithoutTaskkill()
    {
        string script = GitHubReleaseUpdater.BuildSelfUpdateScript(
            12345,
            @"C:\Temp\stage\LaunchDeck.UI.exe",
            @"C:\Apps\LaunchDeck.UI.exe",
            @"C:\Temp\stage");

        Assert.DoesNotContain("taskkill", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PID=12345", script);
        Assert.Contains("copy /Y", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UpdateDeckScript_ExistsWithBranchAndSelectBranchWithoutTaskkill()
    {
        string? cur = AppContext.BaseDirectory;
        string? repoRoot = null;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(cur); i++)
        {
            if (File.Exists(Path.Combine(cur, "scripts", "update-deck.ps1")))
            {
                repoRoot = cur;
                break;
            }
            cur = Directory.GetParent(cur)?.FullName;
        }

        Assert.False(string.IsNullOrEmpty(repoRoot));
        string script = File.ReadAllText(Path.Combine(repoRoot!, "scripts", "update-deck.ps1"));
        Assert.Contains("$Branch", script);
        Assert.Contains("$SelectBranch", script);
        Assert.DoesNotContain("taskkill", script, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class InMemoryRegistryStore : IStartupRegistryStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public string? GetValue(string name) => _values.TryGetValue(name, out string? v) ? v : null;
        public void SetValue(string name, string value) => _values[name] = value;
        public void DeleteValue(string name) => _values.Remove(name);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
