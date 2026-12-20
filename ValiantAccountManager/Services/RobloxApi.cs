using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

namespace ValiantAccountManager.Services;

public sealed class RobloxApi
{
    private static readonly Regex CodeShape = new(@"^[A-Za-z0-9\-]{8,64}$");

    private readonly HttpClient _http;
    private readonly Dictionary<string, string> _csrf = new();

    public RobloxApi()
    {
        _http = new HttpClient(new HttpClientHandler { UseCookies = false, AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
    }

    /// <summary>Sends a request, handling the CSRF handshake (403 + x-csrf-token) and 429 back-off.</summary>
    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, string? cookie)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var req = make();
            req.Headers.Referrer = new Uri("https://www.roblox.com/");
            if (cookie != null)
            {
                req.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
                if (_csrf.TryGetValue(cookie, out var token))
                    req.Headers.TryAddWithoutValidation("x-csrf-token", token);
            }

            var res = await _http.SendAsync(req);

            if (res.StatusCode == HttpStatusCode.Forbidden && cookie != null &&
                res.Headers.TryGetValues("x-csrf-token", out var vals))
            {
                _csrf[cookie] = vals.First();
                res.Dispose();
                continue;
            }
            if (res.StatusCode == (HttpStatusCode)429)
            {
                res.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(3 * (attempt + 1)));
                continue;
            }
            return res;
        }
        throw new InvalidOperationException("Roblox rejected the request repeatedly (rate limit or token problem). Try again in a minute.");
    }

    /// <summary>Checks that a cookie is a live session and returns who it belongs to.</summary>
    public async Task<(long Id, string Name)?> GetAuthenticatedAsync(string cookie)
    {
        using var res = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get, "https://users.roblox.com/v1/users/authenticated"), cookie);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return (doc.RootElement.GetProperty("id").GetInt64(), doc.RootElement.GetProperty("name").GetString() ?? "");
    }

    /// <summary>One-time ticket that lets a fresh client log in as this account.</summary>
    public async Task<string> GetAuthTicketAsync(string cookie)
    {
        using var res = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket")
            { Content = new StringContent("{}", Encoding.UTF8, "application/json") }, cookie);

        if (res.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("Session expired - log in to this account again.");
        if (res.Headers.TryGetValues("rbx-authentication-ticket", out var v))
            return v.First();
        throw new InvalidOperationException($"No authentication ticket returned (HTTP {(int)res.StatusCode}).");
    }

    public async Task<long?> GetUserIdAsync(string username)
    {
        var body = JsonSerializer.Serialize(new { usernames = new[] { username }, excludeBannedUsers = true });
        using var res = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, "https://users.roblox.com/v1/usernames/users")
            { Content = new StringContent(body, Encoding.UTF8, "application/json") }, null);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        return data.GetArrayLength() > 0 ? data[0].GetProperty("id").GetInt64() : null;
    }

    /// <summary>Accepts roblox.com/games/ID/...?privateServerLinkCode=X or a roblox.com/share?code=X&amp;type=Server link.</summary>
    public async Task<(long PlaceId, string LinkCode)?> ResolvePrivateServerAsync(string link, string cookie)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri)) return null;
        var q = HttpUtility.ParseQueryString(uri.Query);

        var direct = q["privateServerLinkCode"];
        if (direct != null)
        {
            var seg = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var i = Array.IndexOf(seg, "games");
            if (i >= 0 && i + 1 < seg.Length && long.TryParse(seg[i + 1], out var pid))
                return (pid, direct);
            return null;
        }

        var code = q["code"];
        if (code != null && uri.AbsolutePath.TrimEnd('/').EndsWith("/share", StringComparison.OrdinalIgnoreCase))
            return await ResolveShareCodeAsync(code, cookie);
        return null;
    }

    /// <summary>Turns a share-link code into the private server's place ID and link code. Null if it is not one.</summary>
    public async Task<(long PlaceId, string LinkCode)?> ResolveShareCodeAsync(string code, string cookie)
    {
        if (!CodeShape.IsMatch(code)) return null;
        var body = JsonSerializer.Serialize(new { linkId = code, linkType = "Server" });
        using var res = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, "https://apis.roblox.com/sharelinks/v1/resolve-link")
            { Content = new StringContent(body, Encoding.UTF8, "application/json") }, cookie);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        if (doc.RootElement.TryGetProperty("privateServerInviteData", out var d) && d.ValueKind == JsonValueKind.Object)
            return (d.GetProperty("placeId").GetInt64(), d.GetProperty("linkCode").GetString() ?? "");
        return null;
    }

    /// <summary>Display name of a place, for the Home screen. Null if it cannot be read.</summary>
    public async Task<string?> GetPlaceNameAsync(string placeId, string cookie)
    {
        using var res = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get,
                "https://games.roblox.com/v1/games/multiget-place-details?placeIds=" + Uri.EscapeDataString(placeId)), cookie);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0
            ? doc.RootElement[0].GetProperty("name").GetString()
            : null;
    }

    /// <summary>Job IDs of public servers that still have room (first page, up to 100).</summary>
    public async Task<List<string>> GetPublicServersAsync(string placeId, string cookie)
    {
        var ids = new List<string>();
        using var res = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get,
                $"https://games.roblox.com/v1/games/{Uri.EscapeDataString(placeId)}/servers/Public?sortOrder=Desc&excludeFullGames=true&limit=100"), cookie);
        if (!res.IsSuccessStatusCode) return ids;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        if (!doc.RootElement.TryGetProperty("data", out var data)) return ids;
        foreach (var s in data.EnumerateArray())
            if (s.TryGetProperty("id", out var id) && id.GetString() is { } str) ids.Add(str);
        return ids;
    }

    /// <summary>Headshot picture URLs for the Home cards and Accounts list.</summary>
    public async Task<Dictionary<long, string>> GetAvatarUrlsAsync(IEnumerable<long> userIds)
    {
        var map = new Dictionary<long, string>();
        var ids = string.Join(",", userIds.Take(100));
        using var res = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get,
                $"https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds={ids}&size=150x150&format=Png&isCircular=false"), null);
        if (!res.IsSuccessStatusCode) return map;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        if (!doc.RootElement.TryGetProperty("data", out var data)) return map;
        foreach (var d in data.EnumerateArray())
        {
            if (d.TryGetProperty("targetId", out var t) && d.TryGetProperty("imageUrl", out var u) && u.GetString() is { Length: > 0 } url)
                map[t.GetInt64()] = url;
        }
        return map;
    }
}
