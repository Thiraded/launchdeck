using System.Text;
using System.Text.Json;

namespace LaunchDeck.Core.GoogleTasks;

/// <summary>
/// Persists Google OAuth tokens and client configuration encrypted with DPAPI under %LocalAppData%\LaunchDeck.
/// </summary>
public sealed class SecureTokenStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _directoryPath;

    public SecureTokenStore(string? directoryPath = null)
    {
        _directoryPath = string.IsNullOrWhiteSpace(directoryPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LaunchDeck")
            : directoryPath;
    }

    public string TokenFilePath => Path.Combine(_directoryPath, "google_tasks_token.dat");
    public string ClientConfigFilePath => Path.Combine(_directoryPath, "google_oauth_client.dat");
    public string ClientConfigFallbackJsonPath => Path.Combine(_directoryPath, "client_secret.json");

    public GoogleAuthToken? LoadToken() => ReadEncrypted<GoogleAuthToken>(TokenFilePath);

    public void SaveToken(GoogleAuthToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        WriteEncrypted(TokenFilePath, token);
    }

    public void DeleteToken() => DeleteIfExists(TokenFilePath);

    public GoogleOAuthClientConfig? LoadClientConfig()
    {
        GoogleOAuthClientConfig? existing = ReadEncrypted<GoogleOAuthClientConfig>(ClientConfigFilePath);
        if (existing is not null)
        {
            return existing;
        }

        try
        {
            if (File.Exists(ClientConfigFallbackJsonPath))
            {
                string json = File.ReadAllText(ClientConfigFallbackJsonPath);
                if (GoogleOAuthClientConfig.TryParseClientSecretJson(json, out GoogleOAuthClientConfig? parsed, out _) &&
                    parsed is not null)
                {
                    SaveClientConfig(parsed);
                    DeleteIfExists(ClientConfigFallbackJsonPath);
                    return parsed;
                }
            }
        }
        catch
        {
            // Ignore malformed or unreadable fallback JSON.
        }

        return null;
    }

    public void SaveClientConfig(GoogleOAuthClientConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        WriteEncrypted(ClientConfigFilePath, config);
    }

    public void DeleteClientConfig() => DeleteIfExists(ClientConfigFilePath);

    private static T? ReadEncrypted<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }
            byte[] encrypted = File.ReadAllBytes(path);
            if (encrypted.Length == 0)
            {
                return null;
            }
            byte[] plain = DpapiProtector.Unprotect(encrypted);
            string json = Encoding.UTF8.GetString(plain);
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private void WriteEncrypted<T>(string path, T value)
    {
        Directory.CreateDirectory(_directoryPath);
        string json = JsonSerializer.Serialize(value, JsonOptions);
        byte[] plain = Encoding.UTF8.GetBytes(json);
        byte[] encrypted = DpapiProtector.Protect(plain);

        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(tmp, encrypted);
        File.Move(tmp, path, overwrite: true);
    }

    private static void DeleteIfExists(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failures.
        }
    }
}
