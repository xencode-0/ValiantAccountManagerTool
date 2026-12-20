using System.Diagnostics;
using System.Text.RegularExpressions;
using ValiantAccountManager.Models;

namespace ValiantAccountManager.Services;

public enum TargetKind { Place, PrivateServer, Player, ServerJob }

/// <param name="PlaceId">Place to join (empty for Player).</param>
/// <param name="Value">Private link code, user id, or server job id depending on Kind.</param>
public sealed record LaunchTarget(TargetKind Kind, string PlaceId, string Value);

public sealed class LaunchService
{
    private const string ClientProcess = "RobloxPlayerBeta";
    private static readonly Regex BareCode = new(@"^[A-Za-z0-9\-]{20,}$");
    private static readonly SemaphoreSlim Gate = new(1, 1);   // one launch at a time, so new windows map to the right account

    private readonly RobloxApi _api;

    public LaunchService(RobloxApi api) => _api = api;

    /// <summary>Turns what the user typed into a concrete target. Done once per batch.</summary>
    public async Task<LaunchTarget> ResolveTargetAsync(int mode, string placeIdBox, string value, string cookie)
    {
        // A private server link or code in the second box always wins, so it can never
        // silently send everyone to a public server just because "Game" was selected.
        if (mode == 0 && LooksLikePrivate(value)) mode = 1;

        switch (mode)
        {
            case 0:
                return new(TargetKind.Place, RequirePlace(placeIdBox), "");
            case 1:
                return await ResolvePrivateAsync(value, placeIdBox, cookie);
            case 2:
            {
                if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException("Enter a username.");
                var id = await _api.GetUserIdAsync(value)
                         ?? throw new InvalidOperationException($"User '{value}' was not found.");
                return new(TargetKind.Player, "", id.ToString());
            }
            default:
                if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException("Enter a server job ID.");
                return new(TargetKind.ServerJob, RequirePlace(placeIdBox), value.Trim());
        }
    }

    private async Task<LaunchTarget> ResolvePrivateAsync(string input, string placeIdBox, string cookie)
    {
        input = input.Trim();
        if (input.Length == 0)
            throw new InvalidOperationException("Paste the private server link (or its link code) in the second box.");

        // 1) A full link: the place ID is inside it, so the place ID box is not needed.
        if (Uri.TryCreate(input, UriKind.Absolute, out _))
        {
            var r = await _api.ResolvePrivateServerAsync(input, cookie)
                    ?? throw new InvalidOperationException(
                        "Could not read that private server link. Open it in your browser and copy the link from the address bar.");
            return new(TargetKind.PrivateServer, r.PlaceId.ToString(), r.LinkCode);
        }

        // 2) A bare code: it may be a share code (resolves to a place by itself)...
        var shared = await _api.ResolveShareCodeAsync(input, cookie);
        if (shared != null)
            return new(TargetKind.PrivateServer, shared.Value.PlaceId.ToString(), shared.Value.LinkCode);

        // 3) ...or a plain link code, which needs the game's place ID.
        var placeId = TryPlaceId(placeIdBox)
                      ?? throw new InvalidOperationException(
                          "That is a bare private server code. Paste the full private server link instead, or also fill in the game's place ID.");
        return new(TargetKind.PrivateServer, placeId, input);
    }

    /// <summary>Launches one client as this account. Returns the new process id, or 0 if it was not detected.</summary>
    public async Task<int> LaunchAsync(Account account, LaunchTarget target, CancellationToken ct)
    {
        if (!MutexManager.Held)
            throw new InvalidOperationException("Multi-instance is not active. Close all Roblox windows and restart Valiant Account Manager.");

        await Gate.WaitAsync(ct);
        try
        {
            var ticket = await _api.GetAuthTicketAsync(account.Cookie);
            var tracker = Random.Shared.NextInt64(100_000_000_000, 130_000_000_000).ToString();
            var launcherUrl = BuildPlaceLauncherUrl(target, tracker);
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var uri = $"roblox-player:1+launchmode:play+gameinfo:{ticket}+launchtime:{now}" +
                      $"+placelauncherurl:{Uri.EscapeDataString(launcherUrl)}+browsertrackerid:{tracker}" +
                      "+robloxLocale:en_us+gameLocale:en_us+channel:+LaunchExp:InApp";

            var before = CurrentPids();
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });

            // Wait up to ~30 s for the new client process to appear.
            for (var i = 0; i < 60; i++)
            {
                await Task.Delay(500, ct);
                var fresh = CurrentPids().Except(before).ToList();
                if (fresh.Count > 0) return fresh[0];
            }
            return 0;
        }
        finally { Gate.Release(); }
    }

    private static string BuildPlaceLauncherUrl(LaunchTarget t, string tracker)
    {
        const string baseUrl = "https://assetgame.roblox.com/game/PlaceLauncher.ashx?";
        var common = $"browserTrackerId={tracker}&isPlayTogetherGame=false";
        return t.Kind switch
        {
            TargetKind.Place => $"{baseUrl}request=RequestGame&{common}&placeId={t.PlaceId}",
            TargetKind.ServerJob => $"{baseUrl}request=RequestGameJob&{common}&placeId={t.PlaceId}&gameId={Uri.EscapeDataString(t.Value)}",
            TargetKind.PrivateServer => $"{baseUrl}request=RequestPrivateGame&{common}&placeId={t.PlaceId}&linkCode={Uri.EscapeDataString(t.Value)}",
            TargetKind.Player => $"{baseUrl}request=RequestFollowUser&{common}&userId={t.Value}",
            _ => throw new ArgumentOutOfRangeException(nameof(t))
        };
    }

    private static bool LooksLikePrivate(string v)
    {
        v = v.Trim();
        if (v.Length == 0) return false;
        return v.Contains("privateServerLinkCode", StringComparison.OrdinalIgnoreCase)
               || (v.Contains("/share", StringComparison.OrdinalIgnoreCase) && v.Contains("code=", StringComparison.OrdinalIgnoreCase))
               || BareCode.IsMatch(v);
    }

    /// <summary>Accepts a plain number or a game page link like roblox.com/games/123/Name.</summary>
    private static string? TryPlaceId(string s)
    {
        s = s.Trim();
        if (s.Length > 0 && s.All(char.IsDigit)) return s;
        var m = Regex.Match(s, @"/games/(\d+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string RequirePlace(string s) =>
        TryPlaceId(s) ?? throw new InvalidOperationException("Enter the game's place ID (or paste its game page link).");

    private static HashSet<int> CurrentPids()
    {
        var ps = Process.GetProcessesByName(ClientProcess);
        var ids = ps.Select(p => p.Id).ToHashSet();
        foreach (var p in ps) p.Dispose();
        return ids;
    }
}
