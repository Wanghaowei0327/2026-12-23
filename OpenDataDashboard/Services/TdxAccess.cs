using System.Net.Http.Headers;
using System.Net.Http;
using System.IO;
using System.Text;
using System.Text.Json;

namespace OpenDataDashboard.Services;

public sealed record TdxCredentials(string ClientId, string ClientSecret);

public static class TdxAccess
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(35) };
    private static readonly SemaphoreSlim TokenLock = new(1, 1);
    private static string? _token;
    private static DateTime _tokenExpires;
    private static readonly string SettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenDataDashboard", "tdx-credentials.json");

    public static TdxCredentials? LoadCredentials()
    {
        try { return JsonSerializer.Deserialize<TdxCredentials>(File.ReadAllText(SettingsPath)); }
        catch { return null; }
    }

    public static void SaveCredentials(string clientId, string clientSecret)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new TdxCredentials(clientId.Trim(), clientSecret)));
        _token = null;
    }

    public static void ClearCredentials()
    {
        if (File.Exists(SettingsPath)) File.Delete(SettingsPath);
        _token = null;
    }

    public static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken cancellationToken = default)
    {
        var credentials = LoadCredentials() ?? throw new InvalidOperationException("請先設定免費的 TDX Client ID 與 Client Secret。");
        var token = await GetTokenAsync(credentials, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await Client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonDocument.Parse(body);
    }

    private static async Task<string> GetTokenAsync(TdxCredentials credentials, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(_token) && DateTime.UtcNow < _tokenExpires) return _token;
        await TokenLock.WaitAsync(cancellationToken);
        try
        {
            if (!string.IsNullOrWhiteSpace(_token) && DateTime.UtcNow < _tokenExpires) return _token;
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://tdx.transportdata.tw/auth/realms/TDXConnect/protocol/openid-connect/token");
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{credentials.ClientId}:{credentials.ClientSecret}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials" });
            using var response = await Client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            _token = json.RootElement.GetProperty("access_token").GetString();
            var seconds = json.RootElement.TryGetProperty("expires_in", out var expiry) ? expiry.GetInt32() : 3600;
            _tokenExpires = DateTime.UtcNow.AddSeconds(Math.Max(60, seconds - 90));
            return _token ?? throw new InvalidOperationException("TDX 未回傳 access token。");
        }
        finally { TokenLock.Release(); }
    }
}
