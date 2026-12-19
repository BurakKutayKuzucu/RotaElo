using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RotaElo.Services;

public record GoogleClientCredentials(string ClientId, string ClientSecret);

public record GoogleTokenResponse(
    string AccessToken,
    string RefreshToken,
    DateTime ExpiresAtUtc,
    string? ConnectedEmail);

/// <summary>
/// Zero-NuGet Google OAuth 2.0 loopback authentication &amp; silent token refresh service
/// using HttpListener, HttpClient, PKCE (S256), and Windows DPAPI (SecretStoreService).
/// </summary>
public class GoogleAuthService
{
    public const string CalendarScope = "https://www.googleapis.com/auth/calendar";
    public const string TasksScope = "https://www.googleapis.com/auth/tasks";
    public const string EmailScope = "https://www.googleapis.com/auth/userinfo.email";

    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string UserInfoEndpoint = "https://www.googleapis.com/oauth2/v2/userinfo";

    private static readonly HttpClient SharedHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _sendAsync;

    public GoogleAuthService(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? httpSendOverride = null)
    {
        _sendAsync = httpSendOverride ?? ((req, ct) => SharedHttp.SendAsync(req, ct));
    }

    /// <summary>
    /// Parses Google Cloud Console downloaded credentials.json ("installed", "web", or flat format).
    /// </summary>
    public static GoogleClientCredentials ParseCredentialsJson(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            throw new InvalidOperationException("credentials.json içeriği boş.");

        using var doc = JsonDocument.Parse(rawJson);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Geçersiz credentials.json formatı.");

        JsonElement target = root;
        if (root.TryGetProperty("installed", out var inst) && inst.ValueKind == JsonValueKind.Object)
            target = inst;
        else if (root.TryGetProperty("web", out var web) && web.ValueKind == JsonValueKind.Object)
            target = web;

        string clientId = target.TryGetProperty("client_id", out var idEl) ? idEl.GetString()?.Trim() ?? "" : "";
        string clientSecret = target.TryGetProperty("client_secret", out var secEl) ? secEl.GetString()?.Trim() ?? "" : "";

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            throw new InvalidOperationException("credentials.json içinde 'client_id' veya 'client_secret' bulunamadı. Google Cloud'dan Masaüstü Uygulaması (Desktop App) OAuth istemci dosyasını indirdiğinden emin ol.");

        return new GoogleClientCredentials(clientId, clientSecret);
    }

    /// <summary>
    /// Runs full interactive OAuth 2.0 loopback authorization (http://127.0.0.1:&lt;port&gt;/) with PKCE S256.
    /// </summary>
    public async Task<GoogleTokenResponse> AuthorizeInteractiveAsync(
        string clientId,
        string clientSecret,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            throw new InvalidOperationException("Client ID ve Client Secret alanları boş olamaz.");

        int port = GetAvailableLoopbackPort();
        string redirectUri = $"http://127.0.0.1:{port}/";
        string state = GenerateUrlSafeToken(24);
        string codeVerifier = GenerateUrlSafeToken(48);
        string codeChallenge = ComputeS256Challenge(codeVerifier);

        using var listener = new HttpListener();
        listener.Prefixes.Add(redirectUri);
        listener.Start();

        string scopes = Uri.EscapeDataString($"{CalendarScope} {TasksScope} {EmailScope}");
        string authUrl =
            $"{AuthEndpoint}?client_id={Uri.EscapeDataString(clientId.Trim())}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            $"&response_type=code" +
            $"&scope={scopes}" +
            $"&access_type=offline" +
            $"&prompt=consent" +
            $"&state={Uri.EscapeDataString(state)}" +
            $"&code_challenge={Uri.EscapeDataString(codeChallenge)}" +
            $"&code_challenge_method=S256";

        Process.Start(new ProcessStartInfo
        {
            FileName = authUrl,
            UseShellExecute = true
        });

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));

        HttpListenerContext ctx;
        try
        {
            ctx = await listener.GetContextAsync().WaitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("Google OAuth onayı 3 dakika içinde tamamlanmadı. Tekrar dene.");
        }

        string? returnedError = ctx.Request.QueryString["error"];
        string? returnedState = ctx.Request.QueryString["state"];
        string? code = ctx.Request.QueryString["code"];

        if (!string.IsNullOrWhiteSpace(returnedError))
        {
            await WriteCallbackHtmlAsync(ctx.Response, false, $"Google bağlantısı iptal edildi veya reddedildi ({returnedError}).");
            throw new InvalidOperationException($"Google OAuth reddedildi: {returnedError}");
        }

        if (!string.Equals(returnedState, state, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(code))
        {
            await WriteCallbackHtmlAsync(ctx.Response, false, "Güvenlik doğrulaması (state) veya yetkilendirme kodu eksik.");
            throw new InvalidOperationException("OAuth güvenlik doğrulaması (state) eşleşmedi.");
        }

        await WriteCallbackHtmlAsync(ctx.Response, true, "Google bağlantısı onaylandı! Bu sekmeyi kapatıp RotaElo'e dönebilirsin.");

        // Exchange code for access_token & refresh_token
        var form = new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = clientId.Trim(),
            ["client_secret"] = clientSecret.Trim(),
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = codeVerifier
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(form)
        };
        using var resp = await _sendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Google token alma hatası ({(int)resp.StatusCode}): {ExtractOAuthError(body)}");

        var token = ParseTokenJson(body, fallbackRefreshToken: string.Empty);
        string? email = await TryFetchUserEmailAsync(token.AccessToken, ct);
        return token with { ConnectedEmail = email };
    }

    /// <summary>
    /// Returns a valid Google access_token; silently refreshes via refresh_token and saves to DPAPI when expired.
    /// </summary>
    public async Task<string> EnsureValidAccessTokenAsync(
        SecretStoreService secretStore,
        CancellationToken ct = default,
        DateTime? utcNowOverride = null)
    {
        var secrets = secretStore.Load();
        if (string.IsNullOrWhiteSpace(secrets.GoogleClientId) || string.IsNullOrWhiteSpace(secrets.GoogleClientSecret))
            throw new InvalidOperationException("Google Client ID / Client Secret bulunamadı. Kurulum Sihirbazından bağlan.");

        DateTime nowUtc = utcNowOverride ?? DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(secrets.GoogleAccessToken) &&
            secrets.GoogleTokenExpiresAtUtc.HasValue &&
            secrets.GoogleTokenExpiresAtUtc.Value > nowUtc.AddSeconds(90))
        {
            return secrets.GoogleAccessToken;
        }

        if (string.IsNullOrWhiteSpace(secrets.GoogleRefreshToken))
            throw new InvalidOperationException("Google oturum yenileme anahtarı (refresh_token) yok. Kurulum Sihirbazından yeniden bağlan.");

        var form = new Dictionary<string, string>
        {
            ["client_id"] = secrets.GoogleClientId.Trim(),
            ["client_secret"] = secrets.GoogleClientSecret.Trim(),
            ["refresh_token"] = secrets.GoogleRefreshToken.Trim(),
            ["grant_type"] = "refresh_token"
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(form)
        };
        using var resp = await _sendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Google oturumu yenilenemedi ({(int)resp.StatusCode}): {ExtractOAuthError(body)}");

        var refreshed = ParseTokenJson(body, fallbackRefreshToken: secrets.GoogleRefreshToken, utcNowOverride: nowUtc);
        var updatedSecrets = secrets with
        {
            GoogleAccessToken = refreshed.AccessToken,
            GoogleRefreshToken = refreshed.RefreshToken,
            GoogleTokenExpiresAtUtc = refreshed.ExpiresAtUtc
        };
        secretStore.Save(updatedSecrets);
        return refreshed.AccessToken;
    }

    private async Task<string?> TryFetchUserEmailAsync(string accessToken, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, UserInfoEndpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var resp = await _sendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;

            string body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("email", out var em) ? em.GetString()?.Trim() : null;
        }
        catch
        {
            return null;
        }
    }

    private static GoogleTokenResponse ParseTokenJson(string json, string fallbackRefreshToken, DateTime? utcNowOverride = null)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string accessToken = root.TryGetProperty("access_token", out var at) ? at.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(accessToken))
            throw new InvalidOperationException("Google yanıtında access_token bulunamadı.");

        string refreshToken = root.TryGetProperty("refresh_token", out var rt) && !string.IsNullOrWhiteSpace(rt.GetString())
            ? rt.GetString()!
            : fallbackRefreshToken;

        int expiresIn = root.TryGetProperty("expires_in", out var exp) && exp.TryGetInt32(out int secs)
            ? Math.Max(60, secs)
            : 3600;

        DateTime nowUtc = utcNowOverride ?? DateTime.UtcNow;
        return new GoogleTokenResponse(accessToken, refreshToken, nowUtc.AddSeconds(expiresIn), null);
    }

    private static int GetAvailableLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
        tcp.Stop();
        return port;
    }

    private static string GenerateUrlSafeToken(int byteCount)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(byteCount);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string ComputeS256Challenge(string verifier)
    {
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        return Convert.ToBase64String(hash).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string ExtractOAuthError(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            string err = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() ?? "" : "";
            string desc = doc.RootElement.TryGetProperty("error_description", out var d) ? d.GetString() ?? "" : "";
            if (!string.IsNullOrWhiteSpace(desc)) return $"{err}: {desc}";
            if (!string.IsNullOrWhiteSpace(err)) return err;
        }
        catch { }
        return json.Length > 180 ? json[..180] : json;
    }

    private static async Task WriteCallbackHtmlAsync(HttpListenerResponse response, bool success, string message)
    {
        string accent = success ? "#23A55A" : "#DA373C";
        string title = success ? "RotaElo · Google Bağlantısı Tamamlandı" : "RotaElo · Bağlantı Hatası";
        string html =
            $"<!doctype html><html><head><meta charset='utf-8'><title>{title}</title></head>" +
            $"<body style='margin:0;background:#1E1F22;color:#DBDEE1;font-family:Segoe UI,sans-serif;display:flex;align-items:center;justify-content:center;height:100vh;'>" +
            $"<div style='background:#2B2D31;border:1px solid #3F4147;border-top:4px solid {accent};border-radius:14px;padding:28px 32px;max-width:440px;text-align:center;'>" +
            $"<h2 style='margin:0 0 10px 0;font-size:19px;'>{title}</h2>" +
            $"<p style='margin:0;color:#949BA4;font-size:14px;line-height:1.5;'>{WebUtility.HtmlEncode(message)}</p>" +
            $"</div></body></html>";

        byte[] buffer = Encoding.UTF8.GetBytes(html);
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = buffer.Length;
        await response.OutputStream.WriteAsync(buffer);
        response.OutputStream.Close();
    }
}
