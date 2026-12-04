using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace LaunchDeck.Core.GoogleTasks;

/// <summary>
/// Thin REST client for Google Tasks API v1 (https://tasks.googleapis.com/tasks/v1).
/// </summary>
public sealed class GoogleTasksClient : IDisposable
{
    private const string BaseUrl = "https://tasks.googleapis.com/tasks/v1";

    private readonly Func<CancellationToken, Task<string>> _accessTokenProvider;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    public GoogleTasksClient(Func<CancellationToken, Task<string>> accessTokenProvider, HttpClient? httpClient = null)
    {
        _accessTokenProvider = accessTokenProvider ?? throw new ArgumentNullException(nameof(accessTokenProvider));
        if (httpClient is null)
        {
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            _ownsHttpClient = true;
        }
        else
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
    }

    public async Task<IReadOnlyList<GoogleTaskList>> GetTaskListsAsync(CancellationToken ct = default)
    {
        var results = new List<GoogleTaskList>();
        string? pageToken = null;

        do
        {
            string url = $"{BaseUrl}/users/@me/lists?maxResults=100";
            if (!string.IsNullOrEmpty(pageToken))
            {
                url += $"&pageToken={Uri.EscapeDataString(pageToken)}";
            }

            using JsonDocument doc = await SendJsonAsync(HttpMethod.Get, url, null, ct).ConfigureAwait(false);
            if (doc.RootElement.TryGetProperty("items", out JsonElement items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in items.EnumerateArray())
                {
                    string id = GetString(item, "id") ?? string.Empty;
                    if (string.IsNullOrEmpty(id))
                    {
                        continue;
                    }
                    string title = GetString(item, "title") ?? "My Tasks";
                    DateTimeOffset? updated = ParseDate(GetString(item, "updated"));
                    results.Add(new GoogleTaskList(id, title, updated));
                }
            }

            pageToken = GetString(doc.RootElement, "nextPageToken");
        }
        while (!string.IsNullOrEmpty(pageToken));

        return results;
    }

    public async Task<IReadOnlyList<GoogleTaskDto>> GetTasksAsync(
        string taskListId,
        bool showCompleted = true,
        bool showHidden = true,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskListId);

        var results = new List<GoogleTaskDto>();
        string? pageToken = null;
        string escapedListId = Uri.EscapeDataString(taskListId);

        do
        {
            string url = $"{BaseUrl}/lists/{escapedListId}/tasks?maxResults=100" +
                         $"&showCompleted={(showCompleted ? "true" : "false")}" +
                         $"&showHidden={(showHidden ? "true" : "false")}";
            if (!string.IsNullOrEmpty(pageToken))
            {
                url += $"&pageToken={Uri.EscapeDataString(pageToken)}";
            }

            using JsonDocument doc = await SendJsonAsync(HttpMethod.Get, url, null, ct).ConfigureAwait(false);
            if (doc.RootElement.TryGetProperty("items", out JsonElement items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in items.EnumerateArray())
                {
                    GoogleTaskDto? dto = ParseTaskDto(item);
                    if (dto is not null)
                    {
                        results.Add(dto);
                    }
                }
            }

            pageToken = GetString(doc.RootElement, "nextPageToken");
        }
        while (!string.IsNullOrEmpty(pageToken));

        return results;
    }

    public async Task<GoogleTaskDto> CreateTaskAsync(
        string taskListId,
        string title,
        string? notes = null,
        DateTimeOffset? dueUtc = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskListId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var payload = new Dictionary<string, object?>
        {
            ["title"] = title,
            ["status"] = "needsAction"
        };
        if (!string.IsNullOrWhiteSpace(notes))
        {
            payload["notes"] = notes;
        }
        if (dueUtc.HasValue)
        {
            payload["due"] = FormatGoogleDueDate(dueUtc.Value);
        }

        string url = $"{BaseUrl}/lists/{Uri.EscapeDataString(taskListId)}/tasks";
        using JsonDocument doc = await SendJsonAsync(HttpMethod.Post, url, payload, ct).ConfigureAwait(false);
        return ParseTaskDto(doc.RootElement)
            ?? throw new InvalidOperationException("Google Tasks API returned an invalid task payload.");
    }

    public async Task<GoogleTaskDto> UpdateTaskAsync(
        string taskListId,
        string taskId,
        string? title = null,
        string? notes = null,
        DateTimeOffset? dueUtc = null,
        bool clearDue = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskListId);
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);

        var payload = new Dictionary<string, object?>();
        if (title is not null)
        {
            payload["title"] = title;
        }
        if (notes is not null)
        {
            payload["notes"] = notes;
        }
        if (clearDue)
        {
            payload["due"] = null;
        }
        else if (dueUtc.HasValue)
        {
            payload["due"] = FormatGoogleDueDate(dueUtc.Value);
        }

        string url = $"{BaseUrl}/lists/{Uri.EscapeDataString(taskListId)}/tasks/{Uri.EscapeDataString(taskId)}";
        using JsonDocument doc = await SendJsonAsync(HttpMethod.Patch, url, payload, ct).ConfigureAwait(false);
        return ParseTaskDto(doc.RootElement)
            ?? throw new InvalidOperationException("Google Tasks API returned an invalid task payload.");
    }

    public async Task<GoogleTaskDto> SetCompletedAsync(
        string taskListId,
        string taskId,
        bool completed,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskListId);
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);

        var payload = new Dictionary<string, object?>
        {
            ["status"] = completed ? "completed" : "needsAction",
            ["completed"] = completed ? DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) : null
        };

        string url = $"{BaseUrl}/lists/{Uri.EscapeDataString(taskListId)}/tasks/{Uri.EscapeDataString(taskId)}";
        using JsonDocument doc = await SendJsonAsync(HttpMethod.Patch, url, payload, ct).ConfigureAwait(false);
        return ParseTaskDto(doc.RootElement)
            ?? throw new InvalidOperationException("Google Tasks API returned an invalid task payload.");
    }

    public async Task DeleteTaskAsync(string taskListId, string taskId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskListId);
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);

        string url = $"{BaseUrl}/lists/{Uri.EscapeDataString(taskListId)}/tasks/{Uri.EscapeDataString(taskId)}";
        string token = await _accessTokenProvider(ct).ConfigureAwait(false);

        using var req = new HttpRequestMessage(HttpMethod.Delete, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using HttpResponseMessage resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            string err = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new InvalidOperationException(ExtractFriendlyErrorMessage((int)resp.StatusCode, err));
        }
    }

    private async Task<JsonDocument> SendJsonAsync(
        HttpMethod method,
        string url,
        object? payload,
        CancellationToken ct)
    {
        string token = await _accessTokenProvider(ct).ConfigureAwait(false);

        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (payload is not null)
        {
            string json = JsonSerializer.Serialize(payload);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using HttpResponseMessage resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(ExtractFriendlyErrorMessage((int)resp.StatusCode, body));
        }

        return JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
    }

    public static string ExtractFriendlyErrorMessage(int statusCode, string? rawBody)
    {
        if (!string.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(rawBody);
                if (doc.RootElement.TryGetProperty("error", out JsonElement errEl))
                {
                    if (errEl.ValueKind == JsonValueKind.Object &&
                        errEl.TryGetProperty("message", out JsonElement msgEl) &&
                        msgEl.ValueKind == JsonValueKind.String)
                    {
                        string? msg = msgEl.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(msg))
                        {
                            return $"HTTP {statusCode}: {msg}";
                        }
                    }
                    else if (errEl.ValueKind == JsonValueKind.String)
                    {
                        string? msg = errEl.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(msg))
                        {
                            return $"HTTP {statusCode}: {msg}";
                        }
                    }
                }
            }
            catch
            {
                // Fall back to raw text snippet below.
            }

            string trimmed = rawBody.Trim();
            if (trimmed.Length > 240)
            {
                trimmed = trimmed[..240] + "...";
            }
            return $"HTTP {statusCode}: {trimmed}";
        }

        return $"HTTP {statusCode}";
    }

    private static string FormatGoogleDueDate(DateTimeOffset dueUtc) =>
        dueUtc.UtcDateTime.ToString("yyyy-MM-dd'T'00:00:00.000'Z'", CultureInfo.InvariantCulture);

    private static GoogleTaskDto? ParseTaskDto(JsonElement item)
    {
        string? id = GetString(item, "id");
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        return new GoogleTaskDto(
            Id: id,
            Title: GetString(item, "title") ?? string.Empty,
            Notes: GetString(item, "notes"),
            Status: GetString(item, "status") ?? "needsAction",
            DueUtc: ParseDate(GetString(item, "due")),
            CompletedUtc: ParseDate(GetString(item, "completed")),
            UpdatedUtc: ParseDate(GetString(item, "updated")),
            Position: GetString(item, "position"),
            Deleted: item.TryGetProperty("deleted", out JsonElement delEl) && delEl.ValueKind == JsonValueKind.True);
    }

    private static string? GetString(JsonElement el, string prop)
    {
        if (el.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.String)
        {
            return val.GetString();
        }
        return null;
    }

    private static DateTimeOffset? ParseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.ToUniversalTime()
            : null;
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
