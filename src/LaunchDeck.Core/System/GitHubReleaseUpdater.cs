using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace LaunchDeck.Core.System;

public sealed record ReleaseAssetInfo(string Name, string DownloadUrl, long SizeBytes);

public sealed record ReleaseInfo(
    string TagName,
    Version ParsedVersion,
    string Name,
    string HtmlUrl,
    string Body,
    ReleaseAssetInfo? PreferredAsset);

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    Version CurrentVersion,
    ReleaseInfo? LatestRelease,
    string? ErrorMessage);

public sealed record UpdateDownloadProgress(
    string Stage,
    long BytesReceived,
    long? TotalBytes,
    double Percent);

/// <summary>
/// Checks GitHub Releases for newer LaunchDeck builds, downloads with progress reporting,
/// and launches a safe self-update script without using taskkill.
/// </summary>
public sealed class GitHubReleaseUpdater : IDisposable
{
    public const string DefaultOwner = "Thiraded";
    public const string DefaultRepo = "launchdeck";
    public const string ReleasesPageUrl = "https://github.com/Thiraded/launchdeck/releases";

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _owner;
    private readonly string _repo;
    private bool _disposed;

    public GitHubReleaseUpdater(
        HttpClient? httpClient = null,
        string owner = DefaultOwner,
        string repo = DefaultRepo)
    {
        if (httpClient is null)
        {
            _httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            _ownsHttpClient = true;
        }
        else
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }

        _owner = string.IsNullOrWhiteSpace(owner) ? DefaultOwner : owner;
        _repo = string.IsNullOrWhiteSpace(repo) ? DefaultRepo : repo;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(Version currentVersion, CancellationToken ct = default)
    {
        Version normalizedCurrent = NormalizeVersion(currentVersion);
        string apiUrl = $"https://api.github.com/repos/{_owner}/{_repo}/releases/latest";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("LaunchDeck", normalizedCurrent.ToString(3)));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(false, normalizedCurrent, null, "No releases published yet on GitHub.");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
            {
                return new UpdateCheckResult(false, normalizedCurrent, null, "GitHub API rate limit reached. Try again later.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, normalizedCurrent, null, $"GitHub returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
            }

            string json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
            if (!TryParseTagVersion(tagName, out Version? latestVersion))
            {
                return new UpdateCheckResult(false, normalizedCurrent, null, $"Latest release tag '{tagName}' is not a valid version.");
            }

            string releaseName = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? tagName : tagName;
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;
            string body = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;

            var assets = new List<ReleaseAssetInfo>();
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in assetsEl.EnumerateArray())
                {
                    string assetName = item.TryGetProperty("name", out var an) ? an.GetString() ?? string.Empty : string.Empty;
                    string dlUrl = item.TryGetProperty("browser_download_url", out var du) ? du.GetString() ?? string.Empty : string.Empty;
                    long size = item.TryGetProperty("size", out var sz) && sz.TryGetInt64(out long s) ? s : 0;
                    if (!string.IsNullOrWhiteSpace(assetName) && !string.IsNullOrWhiteSpace(dlUrl))
                    {
                        assets.Add(new ReleaseAssetInfo(assetName, dlUrl, size));
                    }
                }
            }

            ReleaseAssetInfo? preferred = SelectPreferredAsset(assets);
            var release = new ReleaseInfo(tagName, latestVersion, releaseName, htmlUrl, body, preferred);
            bool updateAvailable = latestVersion > normalizedCurrent;

            return new UpdateCheckResult(updateAvailable, normalizedCurrent, release, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, normalizedCurrent, null, $"Update check failed: {ex.Message}");
        }
    }

    public async Task<string> DownloadAndStageUpdateAsync(
        ReleaseAssetInfo asset,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (string.IsNullOrWhiteSpace(asset.DownloadUrl))
        {
            throw new InvalidOperationException("Release asset has no download URL.");
        }

        string stagingRoot = Path.Combine(Path.GetTempPath(), "LaunchDeck-Update", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingRoot);

        string safeFileName = Path.GetFileName(asset.Name);
        if (string.IsNullOrWhiteSpace(safeFileName))
        {
            safeFileName = "LaunchDeck-update.zip";
        }

        string downloadedPath = Path.Combine(stagingRoot, safeFileName);
        progress?.Report(new UpdateDownloadProgress("Downloading", 0, asset.SizeBytes > 0 ? asset.SizeBytes : null, 0));

        using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("LaunchDeck", "2.0.0"));

        using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        long? totalBytes = response.Content.Headers.ContentLength ?? (asset.SizeBytes > 0 ? asset.SizeBytes : null);
        long received = 0;

        await using (Stream contentStream = await response.Content.ReadAsStreamAsync(ct))
        await using (var fileStream = new FileStream(downloadedPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            byte[] buffer = new byte[81920];
            int read;
            while ((read = await contentStream.ReadAsync(buffer, ct)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                received += read;
                double pct = totalBytes is > 0
                    ? Math.Clamp((double)received / totalBytes.Value * 90.0, 0, 90.0)
                    : 45.0;
                progress?.Report(new UpdateDownloadProgress("Downloading", received, totalBytes, pct));
            }
        }

        if (string.Equals(Path.GetExtension(downloadedPath), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            progress?.Report(new UpdateDownloadProgress("Ready", received, totalBytes ?? received, 100.0));
            return downloadedPath;
        }

        if (!string.Equals(Path.GetExtension(downloadedPath), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Unsupported update asset format: {safeFileName}");
        }

        progress?.Report(new UpdateDownloadProgress("Extracting", received, totalBytes ?? received, 94.0));
        string extractDir = Path.Combine(stagingRoot, "extracted");
        ZipFile.ExtractToDirectory(downloadedPath, extractDir, overwriteFiles: true);

        string? stagedExe = Directory
            .EnumerateFiles(extractDir, "*.exe", SearchOption.AllDirectories)
            .OrderByDescending(p => Path.GetFileName(p).Contains("LaunchDeck", StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => p.Length)
            .FirstOrDefault();

        if (string.IsNullOrWhiteSpace(stagedExe) || !File.Exists(stagedExe))
        {
            throw new FileNotFoundException("Downloaded archive did not contain a LaunchDeck executable.");
        }

        progress?.Report(new UpdateDownloadProgress("Ready", received, totalBytes ?? received, 100.0));
        return stagedExe;
    }

    public bool TryLaunchSelfUpdate(string stagedExePath, out string message, string? targetExePath = null)
    {
        if (string.IsNullOrWhiteSpace(stagedExePath) || !File.Exists(stagedExePath))
        {
            message = "Staged executable was not found.";
            return false;
        }

        string? resolvedTarget = targetExePath ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(resolvedTarget))
        {
            message = "Current executable path could not be resolved.";
            return false;
        }

        string targetFileName = Path.GetFileName(resolvedTarget);
        if (string.Equals(targetFileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetFileName, "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            message = $"Update staged at {stagedExePath}. Self-replacement is skipped when running via dotnet host.";
            return false;
        }

        string stagingRoot = Path.GetDirectoryName(stagedExePath) ?? Path.GetTempPath();
        // If extracted inside .../extracted, step up one level for cleanup root.
        if (string.Equals(Path.GetFileName(stagingRoot), "extracted", StringComparison.OrdinalIgnoreCase))
        {
            stagingRoot = Path.GetDirectoryName(stagingRoot) ?? stagingRoot;
        }

        string scriptContent = BuildSelfUpdateScript(Environment.ProcessId, stagedExePath, resolvedTarget, stagingRoot);
        string scriptPath = Path.Combine(stagingRoot, "apply-update.cmd");
        File.WriteAllText(scriptPath, scriptContent);

        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{scriptPath}\"\"",
            WorkingDirectory = Path.GetDirectoryName(resolvedTarget) ?? stagingRoot,
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        Process.Start(startInfo);
        message = "Applying update and restarting LaunchDeck...";
        return true;
    }

    public static bool TryParseTagVersion(string? tagName, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return false;
        }

        string trimmed = tagName.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        int suffixIndex = trimmed.IndexOfAny(['-', '+']);
        if (suffixIndex >= 0)
        {
            trimmed = trimmed[..suffixIndex];
        }

        if (!Version.TryParse(trimmed, out Version? parsed) || parsed is null)
        {
            return false;
        }

        version = NormalizeVersion(parsed);
        return true;
    }

    public static Version NormalizeVersion(Version v)
    {
        int major = Math.Max(0, v.Major);
        int minor = Math.Max(0, v.Minor);
        int build = Math.Max(0, v.Build);
        return v.Revision > 0
            ? new Version(major, minor, build, v.Revision)
            : new Version(major, minor, build);
    }

    public static ReleaseAssetInfo? SelectPreferredAsset(IReadOnlyList<ReleaseAssetInfo> assets)
    {
        if (assets.Count == 0)
        {
            return null;
        }

        return assets.FirstOrDefault(a =>
                   a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                   && a.Name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
               ?? assets.FirstOrDefault(a =>
                   a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                   && a.Name.Contains("LaunchDeck", StringComparison.OrdinalIgnoreCase))
               ?? assets.FirstOrDefault(a =>
                   a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                   && a.Name.Contains("LaunchDeck", StringComparison.OrdinalIgnoreCase))
               ?? assets.FirstOrDefault(a =>
                   a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                   || a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
    }

    public static string BuildSelfUpdateScript(int currentPid, string stagedExePath, string targetExePath, string stagingRoot)
    {
        // Wait naturally for the running LaunchDeck PID to exit (no taskkill, bounded retries).
        return $"""
@echo off
setlocal
set "PID={currentPid}"
set "STAGED={stagedExePath}"
set "TARGET={targetExePath}"
set "STAGE_ROOT={stagingRoot}"

set /a ATTEMPTS=0
:wait_loop
tasklist /FI "PID eq %PID%" 2>NUL | findstr /R "\<%PID%\>" >NUL
if errorlevel 1 goto apply_update
set /a ATTEMPTS+=1
if %ATTEMPTS% GEQ 30 goto apply_update
timeout /t 1 /nobreak >NUL
goto wait_loop

:apply_update
copy /Y "%STAGED%" "%TARGET%" >NUL
if errorlevel 1 (
    timeout /t 1 /nobreak >NUL
    copy /Y "%STAGED%" "%TARGET%" >NUL
)
start "" "%TARGET%"
timeout /t 2 /nobreak >NUL
rmdir /s /q "%STAGE_ROOT%" >NUL 2>&1
""";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
