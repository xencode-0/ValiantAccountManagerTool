using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ValiantAccountManager.Services;

/// <summary>Posts alerts to a Discord webhook. Only ever talks to discord.com webhook URLs.</summary>
public static class DiscordService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static bool IsValidWebhook(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) &&
        u.Scheme == Uri.UriSchemeHttps &&
        (u.Host == "discord.com" || u.Host == "discordapp.com" || u.Host.EndsWith(".discord.com")) &&
        u.AbsolutePath.StartsWith("/api/webhooks/");

    public static async Task<bool> SendAsync(string webhook, string userId, string text)
    {
        if (!IsValidWebhook(webhook)) return false;

        var id = userId.Trim();
        var ping = id.Length > 0 && id.All(char.IsDigit) ? id : null;
        var content = (ping != null ? $"<@{ping}> " : "") + text;
        var payload = JsonSerializer.Serialize(new
        {
            content,
            allowed_mentions = new { users = ping != null ? new[] { ping } : Array.Empty<string>() }
        });

        try
        {
            using var res = await Http.PostAsync(webhook.Trim(), new StringContent(payload, Encoding.UTF8, "application/json"));
            return res.IsSuccessStatusCode;
        }
        catch { return false; }
    }
}
