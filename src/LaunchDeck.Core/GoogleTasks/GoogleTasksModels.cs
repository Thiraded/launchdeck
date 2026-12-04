using System.Text.Json;

namespace LaunchDeck.Core.GoogleTasks;

public sealed record GoogleOAuthClientConfig(string ClientId, string? ClientSecret)
{
    public static bool TryParseClientSecretJson(
        string json,
        out GoogleOAuthClientConfig? config,
        out string? error)
    {
        config = null;
        error = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Client configuration JSON is empty.";
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "Expected a JSON object.";
                return false;
            }

            JsonElement source = root;
            if (root.TryGetProperty("installed", out JsonElement installed) && installed.ValueKind == JsonValueKind.Object)
            {
                source = installed;
            }
            else if (root.TryGetProperty("web", out JsonElement web) && web.ValueKind == JsonValueKind.Object)
            {
                source = web;
            }

            if (!source.TryGetProperty("client_id", out JsonElement idEl) || idEl.ValueKind != JsonValueKind.String)
            {
                error = "Missing 'client_id' field.";
                return false;
            }

            string? clientId = idEl.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(clientId))
            {
                error = "'client_id' cannot be empty.";
                return false;
            }

            string? clientSecret = null;
            if (source.TryGetProperty("client_secret", out JsonElement secEl) && secEl.ValueKind == JsonValueKind.String)
            {
                string? raw = secEl.GetString()?.Trim();
                if (!string.IsNullOrEmpty(raw))
                {
                    clientSecret = raw;
                }
            }

            config = new GoogleOAuthClientConfig(clientId, clientSecret);
            return true;
        }
        catch (JsonException ex)
        {
            error = $"Invalid JSON: {ex.Message}";
            return false;
        }
    }
}

public sealed record GoogleAuthToken(
    string AccessToken,
    string? RefreshToken,
    DateTimeOffset ExpiresAtUtc,
    string? Email)
{
    public bool IsExpired(DateTimeOffset utcNow, TimeSpan? skew = null)
    {
        TimeSpan buffer = skew ?? TimeSpan.FromMinutes(2);
        return utcNow >= ExpiresAtUtc.Subtract(buffer);
    }
}

public sealed record GoogleTaskList(
    string Id,
    string Title,
    DateTimeOffset? UpdatedUtc);

public sealed record GoogleTaskDto(
    string Id,
    string Title,
    string? Notes,
    string Status,
    DateTimeOffset? DueUtc,
    DateTimeOffset? CompletedUtc,
    DateTimeOffset? UpdatedUtc,
    string? Position,
    bool Deleted)
{
    public bool IsCompleted => string.Equals(Status, "completed", StringComparison.OrdinalIgnoreCase);
}
