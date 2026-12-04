using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using LaunchDeck.Core.GoogleTasks;
using LaunchDeck.Core.StickyTasks;
using LaunchDeck.Core.System;

namespace LaunchDeck.Tests;

public sealed class GoogleTasksAndStickyStoreTests
{
    [Fact]
    public void DpapiProtector_RoundTripsPlaintextAndHandlesEmpty()
    {
        byte[] emptyOut = DpapiProtector.Protect([]);
        Assert.Empty(emptyOut);
        Assert.Empty(DpapiProtector.Unprotect([]));

        byte[] secret = Encoding.UTF8.GetBytes("refresh_token=1//abc-xyz-secret");
        byte[] cipher = DpapiProtector.Protect(secret);
        Assert.NotEqual(secret, cipher);

        byte[] decrypted = DpapiProtector.Unprotect(cipher);
        Assert.Equal(secret, decrypted);
    }

    [Fact]
    public void SecureTokenStore_RoundTripsTokenAndClientConfig()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ld-gtoken-{Guid.NewGuid():N}");
        try
        {
            var store = new SecureTokenStore(tempDir);
            Assert.Null(store.LoadToken());
            Assert.Null(store.LoadClientConfig());

            var cfg = new GoogleOAuthClientConfig("12345.apps.googleusercontent.com", "demo-secret");
            store.SaveClientConfig(cfg);
            Assert.Equal(cfg, store.LoadClientConfig());

            var token = new GoogleAuthToken(
                "ya29.access",
                "1//refresh",
                new DateTimeOffset(2026, 12, 4, 15, 0, 0, TimeSpan.Zero),
                "dev@example.com");
            store.SaveToken(token);
            GoogleAuthToken? loaded = store.LoadToken();
            Assert.Equal(token, loaded);

            store.DeleteToken();
            Assert.Null(store.LoadToken());
            store.DeleteClientConfig();
            Assert.Null(store.LoadClientConfig());
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void GoogleOAuthClientConfig_TryParseClientSecretJson_SupportsInstalledAndFlatFormats()
    {
        string installedJson = """
            {
              "installed": {
                "client_id": "111-installed.apps.googleusercontent.com",
                "client_secret": "sec-111",
                "redirect_uris": ["http://localhost"]
              }
            }
            """;
        Assert.True(GoogleOAuthClientConfig.TryParseClientSecretJson(installedJson, out var installed, out var err1));
        Assert.Null(err1);
        Assert.Equal("111-installed.apps.googleusercontent.com", installed!.ClientId);
        Assert.Equal("sec-111", installed.ClientSecret);

        string flatJson = """{ "client_id": "222-flat.apps.googleusercontent.com" }""";
        Assert.True(GoogleOAuthClientConfig.TryParseClientSecretJson(flatJson, out var flat, out var err2));
        Assert.Null(err2);
        Assert.Equal("222-flat.apps.googleusercontent.com", flat!.ClientId);
        Assert.Null(flat.ClientSecret);

        Assert.False(GoogleOAuthClientConfig.TryParseClientSecretJson("{ bad json", out _, out var err3));
        Assert.NotNull(err3);
    }

    [Fact]
    public void GoogleOAuthService_PkceAndIdTokenHelpers_FollowRfc7636AndJwt()
    {
        // RFC 7636 Appendix B test vector
        const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
        string challenge = GoogleOAuthService.ComputeCodeChallenge(verifier);
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", challenge);

        string authUrl = GoogleOAuthService.BuildAuthorizationUrl(
            "client-id-1",
            "http://127.0.0.1:54321/callback",
            challenge,
            "state-xyz");
        Assert.Contains("code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", authUrl);
        Assert.Contains("code_challenge_method=S256", authUrl);
        Assert.Contains("tasks", authUrl);

        string header = Base64Url("{\"alg\":\"RS256\"}");
        string payload = Base64Url("{\"sub\":\"123\",\"email\":\"user@gmail.com\"}");
        string jwt = $"{header}.{payload}.sig";
        Assert.Equal("user@gmail.com", GoogleOAuthService.TryExtractEmailFromIdToken(jwt));
        Assert.Null(GoogleOAuthService.TryExtractEmailFromIdToken("not-a-jwt"));
    }

    [Fact]
    public async Task GoogleTasksClient_ListsCreatesCompletesAndDeletesViaHttp()
    {
        var requests = new List<(HttpMethod Method, string Uri, string? Body)>();
        var handler = new StubHttpHandler(async req =>
        {
            string? body = req.Content is not null ? await req.Content.ReadAsStringAsync() : null;
            requests.Add((req.Method, req.RequestUri!.ToString(), body));

            if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath.EndsWith("/users/@me/lists"))
            {
                return JsonResp("""{"items":[{"id":"list-1","title":"My Tasks"}]}""");
            }
            if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath.EndsWith("/lists/list-1/tasks"))
            {
                return JsonResp("""{"items":[{"id":"t-1","title":"Check logs","status":"needsAction"}]}""");
            }
            if (req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.EndsWith("/lists/list-1/tasks"))
            {
                return JsonResp("""{"id":"t-2","title":"New Task","notes":"details","status":"needsAction"}""");
            }
            if (req.Method == HttpMethod.Patch && req.RequestUri.AbsolutePath.EndsWith("/lists/list-1/tasks/t-2"))
            {
                return JsonResp("""{"id":"t-2","title":"New Task","status":"completed"}""");
            }
            if (req.Method == HttpMethod.Delete && req.RequestUri.AbsolutePath.EndsWith("/lists/list-1/tasks/t-2"))
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        using var client = new GoogleTasksClient(_ => Task.FromResult("fake-token"), http);

        var lists = await client.GetTaskListsAsync();
        Assert.Single(lists);
        Assert.Equal("list-1", lists[0].Id);

        var tasks = await client.GetTasksAsync("list-1");
        Assert.Single(tasks);
        Assert.False(tasks[0].IsCompleted);

        var created = await client.CreateTaskAsync(
            "list-1",
            "New Task",
            "details",
            new DateTimeOffset(2026, 12, 5, 10, 30, 0, TimeSpan.Zero));
        Assert.Equal("t-2", created.Id);

        var completed = await client.SetCompletedAsync("list-1", "t-2", true);
        Assert.True(completed.IsCompleted);

        await client.DeleteTaskAsync("list-1", "t-2");

        Assert.Equal(5, requests.Count);
        Assert.Contains("2026-12-05T00:00:00.000Z", requests[2].Body);
    }

    [Fact]
    public void StickyTaskStore_CrudAndMergeRemoteTasks_PreservesLocalRemindersAndPins()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ld-sticky-{Guid.NewGuid():N}");
        string file = Path.Combine(tempDir, "sticky_tasks.json");

        try
        {
            var store = new StickyTaskStore(file);

            // Seed a synced item with local reminder & pin coordinates, plus an unsynced local item.
            DateTimeOffset remindAt = new(2026, 12, 4, 16, 0, 0, TimeSpan.Zero);
            var syncedLocal = new StickyTaskItem
            {
                LocalId = "local-1",
                GoogleTaskId = "g-1",
                GoogleTaskListId = "list-a",
                Title = "Old Title",
                RemindAtUtc = remindAt,
                IsPinned = true,
                PinnedX = 420,
                PinnedY = 180,
                UpdatedUtc = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero),
                PendingSync = false
            };
            var staleRemoved = new StickyTaskItem
            {
                LocalId = "local-stale",
                GoogleTaskId = "g-stale",
                GoogleTaskListId = "list-a",
                Title = "Deleted remotely",
                PendingSync = false
            };
            store.Save([syncedLocal, staleRemoved]);

            StickyTaskItem pendingLocal = store.AddTask("Local Offline Note", "keep me");
            Assert.True(pendingLocal.PendingSync);

            var remoteDtos = new List<GoogleTaskDto>
            {
                new("g-1", "Updated Remote Title", "from phone", "needsAction", null, null,
                    new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero), "0001", false),
                new("g-2", "Brand New Remote Task", null, "completed", null,
                    new DateTimeOffset(2026, 12, 4, 11, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 12, 4, 11, 0, 0, TimeSpan.Zero), "0002", false)
            };

            IReadOnlyList<StickyTaskItem> merged = store.MergeRemoteTasks("list-a", remoteDtos);

            // Expect local-1 (updated), g-2 (added), pendingLocal (preserved); local-stale removed.
            Assert.Equal(3, merged.Count);
            StickyTaskItem updatedG1 = merged.Single(t => t.GoogleTaskId == "g-1");
            Assert.Equal("Updated Remote Title", updatedG1.Title);
            Assert.Equal("from phone", updatedG1.Notes);
            Assert.Equal(remindAt, updatedG1.RemindAtUtc);
            Assert.True(updatedG1.IsPinned);
            Assert.Equal(420, updatedG1.PinnedX);
            Assert.Equal(180, updatedG1.PinnedY);

            Assert.Contains(merged, t => t.GoogleTaskId == "g-2" && t.IsCompleted);
            Assert.Contains(merged, t => t.LocalId == pendingLocal.LocalId);
            Assert.DoesNotContain(merged, t => t.GoogleTaskId == "g-stale");

            // Snooze + Complete + Pin mutations
            store.SnoozeReminder("local-1", TimeSpan.FromMinutes(10), remindAt);
            StickyTaskItem? snoozed = store.Load().Single(t => t.LocalId == "local-1");
            Assert.Equal(remindAt.AddMinutes(10), snoozed.RemindAtUtc);
            Assert.False(snoozed.ReminderDismissed);

            store.SetCompleted("local-1", true);
            StickyTaskItem? completed = store.Load().Single(t => t.LocalId == "local-1");
            Assert.True(completed.IsCompleted);
            Assert.True(completed.ReminderDismissed);
            Assert.True(completed.PendingSync);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void AppSettingsStore_ClampsGoogleAutoSyncMinutes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ld-gset-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "settings.json");

        try
        {
            var s = new AppSettings
            {
                GoogleAutoSyncMinutes = -5,
                ReminderSoundEnabled = false,
                GoogleDefaultTaskListId = "list-1"
            };
            AppSettingsStore.Save(s, path);
            AppSettings loaded = AppSettingsStore.Load(path);
            Assert.Equal(5, loaded.GoogleAutoSyncMinutes);
            Assert.False(loaded.ReminderSoundEnabled);
            Assert.Equal("list-1", loaded.GoogleDefaultTaskListId);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ReminderScheduler_FiltersDueItemsAndFormatsCountdowns()
    {
        DateTimeOffset now = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);
        var items = new List<StickyTaskItem>
        {
            new() { LocalId = "due-1", Title = "Due now", RemindAtUtc = now.AddMinutes(-2) },
            new() { LocalId = "due-done", Title = "Done", IsCompleted = true, RemindAtUtc = now.AddMinutes(-5) },
            new() { LocalId = "due-dismissed", Title = "Dismissed", ReminderDismissed = true, RemindAtUtc = now.AddMinutes(-1) },
            new() { LocalId = "future", Title = "Later", RemindAtUtc = now.AddMinutes(15) },
            new() { LocalId = "none", Title = "No reminder", RemindAtUtc = null }
        };

        IReadOnlyList<StickyTaskItem> due = ReminderScheduler.GetDueReminders(items, now);
        Assert.Single(due);
        Assert.Equal("due-1", due[0].LocalId);

        Assert.Equal("15:00", ReminderScheduler.FormatCountdown(now.AddMinutes(15), now));
        Assert.Equal("01:05:09", ReminderScheduler.FormatCountdown(now.AddHours(1).AddMinutes(5).AddSeconds(9), now));
        Assert.Equal("1d 02:00:00", ReminderScheduler.FormatCountdown(now.AddDays(1).AddHours(2), now));
        Assert.Equal("Overdue +02:00", ReminderScheduler.FormatCountdown(now.AddMinutes(-2), now));
        Assert.Equal(string.Empty, ReminderScheduler.FormatCountdown(null, now));
    }

    [Fact]
    public void SecureTokenStore_AutoImportsClientSecretJsonFallbackAndDeletesPlaintext()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ld-gfallback-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new SecureTokenStore(tempDir);
            string json = """
                {
                  "installed": {
                    "client_id": "999-auto.apps.googleusercontent.com",
                    "client_secret": "auto-secret"
                  }
                }
                """;
            File.WriteAllText(store.ClientConfigFallbackJsonPath, json);

            GoogleOAuthClientConfig? loaded = store.LoadClientConfig();
            Assert.NotNull(loaded);
            Assert.Equal("999-auto.apps.googleusercontent.com", loaded!.ClientId);
            Assert.Equal("auto-secret", loaded.ClientSecret);
            Assert.False(File.Exists(store.ClientConfigFallbackJsonPath));
            Assert.True(File.Exists(store.ClientConfigFilePath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void StickyTaskStore_PersistsPinnedWidthAndHeight()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ld-pinbounds-{Guid.NewGuid():N}");
        string file = Path.Combine(tempDir, "sticky_tasks.json");
        try
        {
            var store = new StickyTaskStore(file);
            StickyTaskItem added = store.AddTask("Resize me");
            store.SetPinned(added.LocalId, true, 120, 240, 310, 275);

            StickyTaskItem reloaded = store.Load().Single(t => t.LocalId == added.LocalId);
            Assert.True(reloaded.IsPinned);
            Assert.Equal(120, reloaded.PinnedX);
            Assert.Equal(240, reloaded.PinnedY);
            Assert.Equal(310, reloaded.PinnedWidth);
            Assert.Equal(275, reloaded.PinnedHeight);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void GoogleTasksClient_ExtractsFriendlyErrorMessage()
    {
        string json = """
            {
              "error": {
                "code": 403,
                "message": "Google Tasks API has not been used in project 123 before or it is disabled."
              }
            }
            """;
        string formatted = GoogleTasksClient.ExtractFriendlyErrorMessage(403, json);
        Assert.Equal("HTTP 403: Google Tasks API has not been used in project 123 before or it is disabled.", formatted);

        Assert.Equal("HTTP 500: Bad Gateway", GoogleTasksClient.ExtractFriendlyErrorMessage(500, "Bad Gateway"));
        Assert.Equal("HTTP 401", GoogleTasksClient.ExtractFriendlyErrorMessage(401, null));
    }

    private static string Base64Url(string text) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static HttpResponseMessage JsonResp(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request);
    }
}
