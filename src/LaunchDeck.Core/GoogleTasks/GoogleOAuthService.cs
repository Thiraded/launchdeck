using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LaunchDeck.Core.GoogleTasks;

/// <summary>
/// Handles Google OAuth 2.0 Authorization Code + PKCE over a loopback redirect URI,
/// automatic token refresh, and token revocation.
/// </summary>
public sealed class GoogleOAuthService : IDisposable
{
    public const string TasksScope = "https://www.googleapis.com/auth/tasks";
    public const string DefaultScopes = TasksScope + " openid email";
    private const string AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string RevokeEndpoint = "https://oauth2.googleapis.com/revoke";
    private const string UserInfoEndpoint = "https://openidconnect.googleapis.com/v1/userinfo";

    private readonly SecureTokenStore _tokenStore;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public GoogleOAuthService(SecureTokenStore tokenStore, HttpClient? httpClient = null)
    {
        _tokenStore = tokenStore ?? throw new ArgumentNullException(nameof(tokenStore));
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

    public static string GenerateCodeVerifier()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        return Base64UrlEncode(bytes);
    }

    public static string ComputeCodeChallenge(string verifier)
    {
        ArgumentException.ThrowIfNullOrEmpty(verifier);
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        return Base64UrlEncode(hash);
    }

    public static string BuildAuthorizationUrl(
        string clientId,
        string redirectUri,
        string codeChallenge,
        string state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(redirectUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(codeChallenge);
        ArgumentException.ThrowIfNullOrWhiteSpace(state);

        string query = string.Join("&",
            $"client_id={Uri.EscapeDataString(clientId)}",
            $"redirect_uri={Uri.EscapeDataString(redirectUri)}",
            "response_type=code",
            $"scope={Uri.EscapeDataString(DefaultScopes)}",
            $"code_challenge={Uri.EscapeDataString(codeChallenge)}",
            "code_challenge_method=S256",
            $"state={Uri.EscapeDataString(state)}",
            "access_type=offline",
            "prompt=consent");

        return $"{AuthorizationEndpoint}?{query}";
    }

    public static string? TryExtractEmailFromIdToken(string? idToken)
    {
        if (string.IsNullOrWhiteSpace(idToken))
        {
            return null;
        }

        string[] parts = idToken.Split('.');
        if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[1]))
        {
            return null;
        }

        try
        {
            byte[] payloadBytes = Base64UrlDecode(parts[1]);
            using JsonDocument doc = JsonDocument.Parse(payloadBytes);
            if (doc.RootElement.TryGetProperty("email", out JsonElement emailEl) &&
                emailEl.ValueKind == JsonValueKind.String)
            {
                string? email = emailEl.GetString()?.Trim();
                return string.IsNullOrEmpty(email) ? null : email;
            }
        }
        catch
        {
            // Ignore malformed JWT payloads.
        }

        return null;
    }

    public async Task<GoogleAuthToken> SignInAsync(
        GoogleOAuthClientConfig clientConfig,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(clientConfig);
        if (string.IsNullOrWhiteSpace(clientConfig.ClientId))
        {
            throw new ArgumentException("ClientId is required.", nameof(clientConfig));
        }

        int port = GetFreeLoopbackPort();
        string prefix = $"http://127.0.0.1:{port}/callback/";
        string redirectUri = $"http://127.0.0.1:{port}/callback";
        string verifier = GenerateCodeVerifier();
        string challenge = ComputeCodeChallenge(verifier);
        string state = Base64UrlEncode(RandomNumberGenerator.GetBytes(24));

        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();

        string authUrl = BuildAuthorizationUrl(clientConfig.ClientId, redirectUri, challenge, state);
        LaunchSystemBrowser(authUrl);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));

        HttpListenerContext context;
        try
        {
            context = await WaitForCallbackAsync(listener, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("Google sign-in timed out after 3 minutes.");
        }

        string? code = context.Request.QueryString["code"];
        string? returnedState = context.Request.QueryString["state"];
        string? oauthError = context.Request.QueryString["error"];

        if (!string.IsNullOrEmpty(oauthError))
        {
            await WriteHtmlResponseAsync(
                context.Response,
                400,
                "Sign-in Cancelled",
                $"Google returned an authorization error: {WebUtility.HtmlEncode(oauthError)}. You may close this tab.")
                .ConfigureAwait(false);
            throw new InvalidOperationException($"Google OAuth failed: {oauthError}");
        }

        if (!string.Equals(returnedState, state, StringComparison.Ordinal))
        {
            await WriteHtmlResponseAsync(
                context.Response,
                400,
                "Invalid State",
                "Security state mismatch. Please retry signing in from LaunchDeck Settings.")
                .ConfigureAwait(false);
            throw new InvalidOperationException("OAuth state mismatch.");
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            await WriteHtmlResponseAsync(
                context.Response,
                400,
                "Missing Authorization Code",
                "No authorization code was received. Please retry signing in from LaunchDeck Settings.")
                .ConfigureAwait(false);
            throw new InvalidOperationException("Missing OAuth authorization code.");
        }

        await WriteHtmlResponseAsync(
            context.Response,
            200,
            "LaunchDeck Connected",
            "Google Tasks is now connected to LaunchDeck. You can close this browser tab and return to the app.")
            .ConfigureAwait(false);

        GoogleAuthToken token = await ExchangeCodeForTokenAsync(
            clientConfig,
            code,
            verifier,
            redirectUri,
            ct).ConfigureAwait(false);

        _tokenStore.SaveClientConfig(clientConfig);
        _tokenStore.SaveToken(token);
        return token;
    }

    public async Task<string> GetValidAccessTokenAsync(CancellationToken ct = default)
    {
        GoogleAuthToken? current = _tokenStore.LoadToken()
            ?? throw new InvalidOperationException("Not signed in to Google Tasks.");

        if (!current.IsExpired(DateTimeOffset.UtcNow))
        {
            return current.AccessToken;
        }

        await _refreshLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            current = _tokenStore.LoadToken()
                ?? throw new InvalidOperationException("Not signed in to Google Tasks.");
            if (!current.IsExpired(DateTimeOffset.UtcNow))
            {
                return current.AccessToken;
            }

            if (string.IsNullOrWhiteSpace(current.RefreshToken))
            {
                throw new InvalidOperationException("Google session expired and no refresh token is available. Please sign in again.");
            }

            GoogleOAuthClientConfig clientConfig = _tokenStore.LoadClientConfig()
                ?? throw new InvalidOperationException("Google OAuth client configuration is missing.");

            GoogleAuthToken refreshed = await RefreshTokenAsync(clientConfig, current, ct).ConfigureAwait(false);
            _tokenStore.SaveToken(refreshed);
            return refreshed.AccessToken;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task SignOutAsync(CancellationToken ct = default)
    {
        GoogleAuthToken? token = _tokenStore.LoadToken();
        if (token is not null)
        {
            string? tokenToRevoke = !string.IsNullOrWhiteSpace(token.RefreshToken)
                ? token.RefreshToken
                : token.AccessToken;

            if (!string.IsNullOrWhiteSpace(tokenToRevoke))
            {
                try
                {
                    using var content = new FormUrlEncodedContent(
                    [
                        new KeyValuePair<string, string>("token", tokenToRevoke)
                    ]);
                    using var _ = await _httpClient.PostAsync(RevokeEndpoint, content, ct).ConfigureAwait(false);
                }
                catch
                {
                    // Best-effort revocation; local credentials are still cleared below.
                }
            }
        }

        _tokenStore.DeleteToken();
    }

    private async Task<GoogleAuthToken> ExchangeCodeForTokenAsync(
        GoogleOAuthClientConfig clientConfig,
        string code,
        string codeVerifier,
        string redirectUri,
        CancellationToken ct)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("client_id", clientConfig.ClientId),
            new("code", code),
            new("code_verifier", codeVerifier),
            new("redirect_uri", redirectUri),
            new("grant_type", "authorization_code")
        };
        if (!string.IsNullOrWhiteSpace(clientConfig.ClientSecret))
        {
            form.Add(new("client_secret", clientConfig.ClientSecret));
        }

        using var reqContent = new FormUrlEncodedContent(form);
        using HttpResponseMessage resp = await _httpClient.PostAsync(TokenEndpoint, reqContent, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Token exchange failed ({(int)resp.StatusCode}): {body}");
        }

        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;

        string accessToken = root.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Google token response omitted access_token.");
        string? refreshToken = root.TryGetProperty("refresh_token", out JsonElement rtEl) ? rtEl.GetString() : null;
        int expiresIn = root.TryGetProperty("expires_in", out JsonElement expEl) && expEl.TryGetInt32(out int sec)
            ? sec
            : 3600;
        string? idToken = root.TryGetProperty("id_token", out JsonElement idEl) ? idEl.GetString() : null;

        string? email = TryExtractEmailFromIdToken(idToken);
        if (string.IsNullOrWhiteSpace(email))
        {
            email = await TryFetchUserEmailAsync(accessToken, ct).ConfigureAwait(false);
        }

        return new GoogleAuthToken(
            accessToken,
            refreshToken,
            DateTimeOffset.UtcNow.AddSeconds(expiresIn),
            email);
    }

    private async Task<GoogleAuthToken> RefreshTokenAsync(
        GoogleOAuthClientConfig clientConfig,
        GoogleAuthToken current,
        CancellationToken ct)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("client_id", clientConfig.ClientId),
            new("refresh_token", current.RefreshToken!),
            new("grant_type", "refresh_token")
        };
        if (!string.IsNullOrWhiteSpace(clientConfig.ClientSecret))
        {
            form.Add(new("client_secret", clientConfig.ClientSecret));
        }

        using var reqContent = new FormUrlEncodedContent(form);
        using HttpResponseMessage resp = await _httpClient.PostAsync(TokenEndpoint, reqContent, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Token refresh failed ({(int)resp.StatusCode}): {body}");
        }

        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;

        string accessToken = root.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Google refresh response omitted access_token.");
        string? refreshToken = root.TryGetProperty("refresh_token", out JsonElement rtEl) &&
                               !string.IsNullOrWhiteSpace(rtEl.GetString())
            ? rtEl.GetString()
            : current.RefreshToken;
        int expiresIn = root.TryGetProperty("expires_in", out JsonElement expEl) && expEl.TryGetInt32(out int sec)
            ? sec
            : 3600;
        string? idToken = root.TryGetProperty("id_token", out JsonElement idEl) ? idEl.GetString() : null;
        string? email = TryExtractEmailFromIdToken(idToken) ?? current.Email;

        return new GoogleAuthToken(
            accessToken,
            refreshToken,
            DateTimeOffset.UtcNow.AddSeconds(expiresIn),
            email);
    }

    private async Task<string?> TryFetchUserEmailAsync(string accessToken, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, UserInfoEndpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using HttpResponseMessage resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }
            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("email", out JsonElement emailEl) &&
                emailEl.ValueKind == JsonValueKind.String)
            {
                return emailEl.GetString()?.Trim();
            }
        }
        catch
        {
            // Email display is optional.
        }
        return null;
    }

    private static async Task<HttpListenerContext> WaitForCallbackAsync(HttpListener listener, CancellationToken ct)
    {
        using CancellationTokenRegistration reg = ct.Register(() =>
        {
            try
            {
                listener.Stop();
            }
            catch
            {
                // Ignore listener stop errors on cancellation.
            }
        });

        while (true)
        {
            HttpListenerContext ctx = await listener.GetContextAsync().ConfigureAwait(false);
            // Ignore browser favicon probes so we capture the real OAuth callback.
            if (ctx.Request.Url?.AbsolutePath.StartsWith("/callback", StringComparison.OrdinalIgnoreCase) == true)
            {
                return ctx;
            }

            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }
    }

    private static async Task WriteHtmlResponseAsync(
        HttpListenerResponse response,
        int statusCode,
        string heading,
        string message)
    {
        string html = $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <title>{{WebUtility.HtmlEncode(heading)}}</title>
              <style>
                body { font-family: 'Segoe UI', sans-serif; background: #0F131C; color: #F8FAFC; display: flex; align-items: center; justify-content: center; height: 100vh; margin: 0; }
                .card { background: #192030; border: 1px solid #2B354B; border-radius: 14px; padding: 28px 34px; max-width: 420px; text-align: center; }
                h2 { margin: 0 0 10px; color: #4F8CFF; font-size: 20px; }
                p { margin: 0; color: #94A3B8; line-height: 1.5; font-size: 14px; }
              </style>
            </head>
            <body>
              <div class="card">
                <h2>{{WebUtility.HtmlEncode(heading)}}</h2>
                <p>{{message}}</p>
              </div>
            </body>
            </html>
            """;

        byte[] bytes = Encoding.UTF8.GetBytes(html);
        response.StatusCode = statusCode;
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        response.Close();
    }

    private static int GetFreeLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    private static void LaunchSystemBrowser(string url)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = url,
            UseShellExecute = true
        });
    }

    private static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string input)
    {
        string padded = input.Replace('-', '+').Replace('_', '/');
        int mod = padded.Length % 4;
        if (mod > 0)
        {
            padded = padded.PadRight(padded.Length + (4 - mod), '=');
        }
        return Convert.FromBase64String(padded);
    }

    public void Dispose()
    {
        _refreshLock.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
