// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Net.Http.Json;
using System.Text.Json;

namespace MacSkua.PacketPoC.Protocol;

public sealed record AqwServerInfo(
    string Name,
    string Ip,
    int Port,
    int PlayerCount,
    int MaxPlayers,
    bool Online,
    bool UpgradeOnly,
    int ChatLevel);

public sealed record AqwLoginResult(
    bool Success,
    string Username,
    int UserId,
    string Token,
    string? ErrorMessage,
    IReadOnlyList<AqwServerInfo> Servers);

public sealed class AqwHttpClient : IDisposable
{
    private const string LoginUrl = "https://game.aq.com/game/api/login/now";
    private const string GameVersionUrl = "https://game.aq.com/game/api/data/gameversion";
    private const string ServersPrimaryUrl = "https://game.aq.com/game/api/data/servers";
    private const string ServersFallbackUrl = "http://content.aq.com/game/api/data/servers";

    private readonly HttpClient _http;

    public AqwHttpClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36");
        }
    }

    public async Task<AqwLoginResult> LoginAsync(string username, string password, CancellationToken ct)
    {
        var payload = new
        {
            user = username,
            pass = password,
            option = 1
        };

        using HttpResponseMessage response = await _http.PostAsJsonAsync(LoginUrl, payload, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return new AqwLoginResult(false, username, 0, string.Empty, $"HTTP {(int)response.StatusCode}: {body}", Array.Empty<AqwServerInfo>());
        }

        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;

        if (!root.TryGetProperty("login", out JsonElement loginEl) || loginEl.ValueKind != JsonValueKind.Object)
        {
            return new AqwLoginResult(false, username, 0, string.Empty, "Missing 'login' object in HTTP response.", Array.Empty<AqwServerInfo>());
        }

        int bSuccess = ReadInt(loginEl, "bSuccess", 0);
        string sMsg = ReadString(loginEl, "sMsg", string.Empty);
        if (bSuccess != 1)
        {
            return new AqwLoginResult(false, username, 0, string.Empty, string.IsNullOrWhiteSpace(sMsg) ? "Login rejected by server." : sMsg, Array.Empty<AqwServerInfo>());
        }

        string token = ReadString(loginEl, "sToken", string.Empty);
        string resolvedUser = ReadString(loginEl, "unm", username);
        int userId = ReadInt(loginEl, "userid", 0);

        List<AqwServerInfo> servers = new();
        if (root.TryGetProperty("servers", out JsonElement serversEl) && serversEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement s in serversEl.EnumerateArray())
            {
                servers.Add(ParseServer(s));
            }
        }

        if (servers.Count == 0)
        {
            servers.AddRange(await GetServersAsync(ct).ConfigureAwait(false));
        }

        return new AqwLoginResult(
            Success: !string.IsNullOrWhiteSpace(token),
            Username: resolvedUser,
            UserId: userId,
            Token: token,
            ErrorMessage: string.IsNullOrWhiteSpace(token) ? "Empty sToken in login response." : null,
            Servers: servers);
    }

    public async Task<(string ClientVersion, string BuildTag)> GetGameVersionInfoAsync(CancellationToken ct = default)
    {
        string buildTag = string.Empty;
        try
        {
            string json = await _http.GetStringAsync(GameVersionUrl, ct).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            buildTag = ReadString(doc.RootElement, "sVersion", string.Empty);

            // Only trust a numeric x.y version if AE ever returns one here;
            // currently sVersion is a build tag like "R0048", NOT the SFS client version (e.g. "5.31").
            if (!string.IsNullOrWhiteSpace(buildTag) &&
                System.Text.RegularExpressions.Regex.IsMatch(buildTag.Trim(), @"^\d+\.\d+(\.\d+)?$"))
            {
                return (buildTag.Trim(), buildTag.Trim());
            }
        }
        catch
        {
            // Fall through to cached / minimum version
        }

        return (string.Empty, buildTag);
    }

    public async Task<string> GetGameVersionAsync(CancellationToken ct = default)
    {
        (string numericVer, _) = await GetGameVersionInfoAsync(ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(numericVer) ? "5.31" : numericVer;
    }

    public async Task<IReadOnlyList<AqwServerInfo>> GetServersAsync(CancellationToken ct)
    {
        foreach (string url in new[] { ServersPrimaryUrl, ServersFallbackUrl })
        {
            try
            {
                string json = await _http.GetStringAsync(url, ct).ConfigureAwait(false);
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                    continue;

                List<AqwServerInfo> result = new();
                foreach (JsonElement el in doc.RootElement.EnumerateArray())
                {
                    result.Add(ParseServer(el));
                }
                if (result.Count > 0)
                    return result;
            }
            catch
            {
                // Try fallback URL
            }
        }

        return Array.Empty<AqwServerInfo>();
    }

    public static AqwServerInfo? SelectServer(IReadOnlyList<AqwServerInfo> servers, string? requestedName)
    {
        if (servers.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(requestedName))
        {
            AqwServerInfo? exact = servers.FirstOrDefault(s =>
                s.Online && string.Equals(s.Name, requestedName, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
                return exact;

            AqwServerInfo? partial = servers.FirstOrDefault(s =>
                s.Online && s.Name.Contains(requestedName, StringComparison.OrdinalIgnoreCase));
            if (partial is not null)
                return partial;
        }

        return servers.FirstOrDefault(s =>
            s.Online &&
            !s.UpgradeOnly &&
            !s.Name.Contains("Test", StringComparison.OrdinalIgnoreCase) &&
            (s.MaxPlayers <= 0 || s.PlayerCount < s.MaxPlayers));
    }

    private static AqwServerInfo ParseServer(JsonElement el)
    {
        return new AqwServerInfo(
            Name: ReadString(el, "sName", string.Empty),
            Ip: ReadString(el, "sIP", string.Empty),
            Port: ReadInt(el, "iPort", 5588),
            PlayerCount: ReadInt(el, "iCount", 0),
            MaxPlayers: ReadInt(el, "iMax", 0),
            Online: ReadInt(el, "bOnline", 1) == 1,
            UpgradeOnly: ReadInt(el, "bUpg", 0) == 1,
            ChatLevel: ReadInt(el, "iChat", 2));
    }

    private static string ReadString(JsonElement el, string prop, string fallback)
    {
        if (!el.TryGetProperty(prop, out JsonElement val))
            return fallback;

        return val.ValueKind switch
        {
            JsonValueKind.String => val.GetString() ?? fallback,
            JsonValueKind.Number => val.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => fallback
        };
    }

    private static int ReadInt(JsonElement el, string prop, int fallback)
    {
        if (!el.TryGetProperty(prop, out JsonElement val))
            return fallback;

        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out int num))
            return num;

        if (val.ValueKind == JsonValueKind.String && int.TryParse(val.GetString(), out int parsed))
            return parsed;

        return fallback;
    }

    public void Dispose()
    {
        _http.Dispose();
    }
}
