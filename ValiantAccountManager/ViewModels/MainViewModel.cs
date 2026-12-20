using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ValiantAccountManager.Models;
using ValiantAccountManager.Services;

namespace ValiantAccountManager.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private static readonly string[] ModeNames = { "Game", "Private server", "Player", "Server job" };

    private readonly RobloxApi _api = new();
    private readonly LaunchService _launcher;
    private readonly Dictionary<int, (TimeSpan Cpu, DateTime At)> _prev = new();
    private readonly HashSet<Guid> _rejoining = new();
    private CancellationTokenSource? _cts;
    private string _activity = "";
    private bool _loading = true;
    private bool _capturing;

    public ObservableCollection<Account> Accounts { get; }
    /// <summary>Accounts with a running client: these are the cards on Home.</summary>
    public ObservableCollection<Account> Running { get; } = new();
    public ObservableCollection<SavedTarget> SavedTargets { get; }

    // navigation / view
    [ObservableProperty] private string _page = "Home";
    [ObservableProperty] private bool _isDetailed = true;

    // launch form
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TargetHint))] private int _modeIndex;
    [ObservableProperty] private string _placeId = "";
    [ObservableProperty] private string _targetValue = "";
    [ObservableProperty] private string _staggerText = "4";
    [ObservableProperty] private string _targetName = "";
    [ObservableProperty] private string _log = "";

    // settings (saved)
    [ObservableProperty] private string _discordWebhook = "";
    [ObservableProperty] private string _discordUserId = "";
    [ObservableProperty] private bool _autoRejoin;
    [ObservableProperty] private bool _previewsEnabled = true;
    [ObservableProperty] private bool _includeMain;
    [ObservableProperty] private bool _spreadServers;

    // home header / stats
    [ObservableProperty] private int _runningCount;
    [ObservableProperty] private string _homeTitle = "No accounts playing";
    [ObservableProperty] private string _homeSubtitle = "Pick accounts, choose a target on the Launch tab, then press Launch.";
    [ObservableProperty] private double _clientsCpu;
    [ObservableProperty] private double _clientsMemPercent;
    [ObservableProperty] private string _loadLabel = "Idle";
    [ObservableProperty] private string _loadColor = "#6B6B6B";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LaunchSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(LaunchAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    private bool _busy;

    public string MultiInstanceStatus => MutexManager.Held
        ? "Multi-instance: active"
        : "Multi-instance: NOT active (close Roblox, restart the app)";

    public string TargetHint => ModeIndex switch
    {
        0 => "Joins the game with the place ID above (a game page link works too). A private server link in the second box is used instead.",
        1 => "Paste the full private server link. If you only have the link code, also fill in the place ID.",
        2 => "Roblox username of the player to follow into their game.",
        _ => "Server job ID. The place ID above is also required."
    };

    public MainViewModel()
    {
        _launcher = new LaunchService(_api);

        var s = SecureStore.Load<AppSettings>("settings.dat") ?? new AppSettings();
        DiscordWebhook = s.DiscordWebhook;
        DiscordUserId = s.DiscordUserId;
        AutoRejoin = s.AutoRejoin;
        PreviewsEnabled = s.PreviewsEnabled;
        IncludeMain = s.IncludeMain;
        SpreadServers = s.SpreadServers;
        ModeIndex = s.ModeIndex;
        PlaceId = s.PlaceId;
        TargetValue = s.TargetValue;
        StaggerText = s.StaggerSeconds.ToString();
        SavedTargets = new ObservableCollection<SavedTarget>(s.SavedTargets);

        Accounts = new ObservableCollection<Account>(SecureStore.Load<List<Account>>("accounts.dat") ?? new List<Account>());
        _loading = false;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => Tick();
        timer.Start();

        var previewTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        previewTimer.Tick += async (_, _) => await PreviewTickAsync();
        previewTimer.Start();

        Append(Accounts.Count == 0 ? "No accounts yet - open the Accounts tab and add one." : $"Loaded {Accounts.Count} account(s).");
        if (!MutexManager.Held) Append("Multi-instance is NOT active. Close all Roblox windows and restart the app.");
        _ = LoadAvatarsAsync();
    }

    // ---------- saving ----------

    partial void OnDiscordWebhookChanged(string value) => SaveSettings();
    partial void OnDiscordUserIdChanged(string value) => SaveSettings();
    partial void OnAutoRejoinChanged(bool value) => SaveSettings();
    partial void OnIncludeMainChanged(bool value) => SaveSettings();
    partial void OnSpreadServersChanged(bool value) => SaveSettings();

    partial void OnPreviewsEnabledChanged(bool value)
    {
        if (_loading) return;   // Accounts does not exist yet while settings are being loaded
        foreach (var a in Accounts)
        {
            if (value) { a.PreviewNote = "Starting..."; }
            else { a.PreviewImage = null; a.PreviewNote = "Previews off"; }
        }
        SaveSettings();
    }

    public void SaveSettings()
    {
        if (_loading) return;
        try
        {
            SecureStore.Save("settings.dat", new AppSettings
            {
                DiscordWebhook = DiscordWebhook,
                DiscordUserId = DiscordUserId,
                AutoRejoin = AutoRejoin,
                PreviewsEnabled = PreviewsEnabled,
                IncludeMain = IncludeMain,
                SpreadServers = SpreadServers,
                ModeIndex = ModeIndex,
                PlaceId = PlaceId,
                TargetValue = TargetValue,
                StaggerSeconds = int.TryParse(StaggerText, out var n) ? n : 4,
                SavedTargets = SavedTargets.ToList()
            });
        }
        catch (Exception ex) { Append("Could not save settings: " + ex.Message); }
    }

    private void SaveAccounts()
    {
        try { SecureStore.Save("accounts.dat", Accounts.ToList()); }
        catch (Exception ex) { Append("Could not save accounts: " + ex.Message); }
    }

    // ---------- accounts ----------

    [RelayCommand]
    private async Task AddAccountAsync()
    {
        var w = new LoginWindow { Owner = Application.Current.MainWindow };
        if (w.ShowDialog() != true || string.IsNullOrEmpty(w.Cookie)) return;

        try
        {
            var me = await _api.GetAuthenticatedAsync(w.Cookie);
            if (me is null) { Append("Login finished, but the session could not be verified."); return; }

            var existing = Accounts.FirstOrDefault(a => a.UserId == me.Value.Id);
            if (existing != null) { existing.Cookie = w.Cookie; Append($"Refreshed session for {existing.Username}."); }
            else
            {
                Accounts.Add(new Account { Username = me.Value.Name, UserId = me.Value.Id, Cookie = w.Cookie });
                Append($"Added {me.Value.Name}.");
            }
            SaveAccounts();
            _ = LoadAvatarsAsync();
        }
        catch (Exception ex) { Append("Could not add account: " + ex.Message); }
    }

    [RelayCommand]
    private void RemoveSelected()
    {
        var remove = Accounts.Where(a => a.Selected).ToList();
        if (remove.Count == 0) return;
        if (MessageBox.Show($"Remove {remove.Count} account(s)?", "Valiant Account Manager",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var a in remove) { a.WantRunning = false; Accounts.Remove(a); }
        SaveAccounts();
        SyncRunning();
    }

    [RelayCommand]
    private void ToggleSelectAll()
    {
        var all = Accounts.Count > 0 && Accounts.All(a => a.Selected);
        foreach (var a in Accounts) a.Selected = !all;
    }

    [RelayCommand]
    private void ToggleMain(Account? account)
    {
        if (account == null) return;
        var make = !account.IsMain;
        foreach (var a in Accounts) a.IsMain = false;   // only one MAIN account
        account.IsMain = make;
        SaveAccounts();
    }

    private async Task LoadAvatarsAsync()
    {
        try
        {
            var ids = Accounts.Select(a => a.UserId).Where(i => i != 0).Distinct().ToList();
            if (ids.Count == 0) return;
            var map = await _api.GetAvatarUrlsAsync(ids);
            foreach (var a in Accounts)
                if (map.TryGetValue(a.UserId, out var url)) a.AvatarUrl = url;
        }
        catch { /* avatars are cosmetic */ }
    }

    // ---------- launching ----------

    private bool CanStart() => !Busy;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task LaunchSelectedAsync() => RunBatchAsync(Accounts.Where(a => a.Selected).ToList());

    // Everyone except MAIN, plus MAIN if you ticked it.
    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task LaunchAllAsync() => RunBatchAsync(Accounts.Where(a => !a.IsMain || a.Selected).ToList());

    [RelayCommand(CanExecute = nameof(Busy))]
    private void Stop() => _cts?.Cancel();

    private async Task RunBatchAsync(List<Account> list)
    {
        list = list.Where(a => a.Pid == 0).ToList();   // skip ones already running
        if (list.Count == 0) { Append("Nothing to launch (tick accounts first, or they are already running)."); return; }
        if (!MutexManager.Held) { Append("Multi-instance is not active - restart the app with Roblox closed."); return; }

        Busy = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SaveSettings();   // remembers the launch form
        try
        {
            var target = await _launcher.ResolveTargetAsync(ModeIndex, PlaceId.Trim(), TargetValue.Trim(), list[0].Cookie);
            Append(target.Kind switch
            {
                TargetKind.PrivateServer => $"Target: private server in place {target.PlaceId}.",
                TargetKind.Player => $"Target: following {TargetValue.Trim()}.",
                TargetKind.ServerJob => $"Target: server {target.Value} in place {target.PlaceId}.",
                _ => $"Target: place {target.PlaceId}."
            });

            _activity = target.Kind == TargetKind.Player
                ? $"Following {TargetValue.Trim()}"
                : (target.Kind == TargetKind.PrivateServer ? "Private server: " : "") + await PlaceNameAsync(target.PlaceId, list[0].Cookie);

            // Optional: each account in its own public server.
            List<string>? servers = null;
            if (SpreadServers && target.Kind == TargetKind.Place)
            {
                servers = await _api.GetPublicServersAsync(target.PlaceId, list[0].Cookie);
                if (servers.Count == 0) { Append("No open public servers found - joining normally."); servers = null; }
                else if (servers.Count < list.Count) Append($"Only {servers.Count} open servers found, so some accounts will share one.");
            }

            var delay = int.TryParse(StaggerText, out var s) ? Math.Clamp(s, 2, 60) : 4;

            for (var i = 0; i < list.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var a = list[i];
                a.Status = "Launching...";
                a.PreviewNote = "Starting...";
                try
                {
                    var t = servers != null
                        ? target with { Kind = TargetKind.ServerJob, Value = servers[i % servers.Count] }
                        : target;

                    var pid = await _launcher.LaunchAsync(a, t, ct);
                    a.Pid = pid;
                    a.StartedAt = DateTime.Now;
                    a.Activity = _activity;
                    a.LastTarget = target;          // rejoin goes to the original target, not one exact server
                    a.RejoinAttempts = 0;
                    a.WantRunning = pid != 0;
                    a.Status = pid != 0 ? $"Running (PID {pid})" : "Launched (window not detected)";
                    Append($"{a.Username}: launched.");
                    SyncRunning();
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    a.Status = "Error";
                    Append($"{a.Username}: {ex.Message}");
                }

                if (i < list.Count - 1) await Task.Delay(TimeSpan.FromSeconds(delay), ct);   // stagger: avoids rate limits
            }
            Append("Batch finished.");
        }
        catch (OperationCanceledException)
        {
            Append("Stopped.");
            foreach (var a in list.Where(x => x.Status == "Launching...")) a.Status = "Idle";
        }
        catch (Exception ex) { Append("Launch failed: " + ex.Message); }
        finally
        {
            Busy = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task<string> PlaceNameAsync(string placeId, string cookie)
    {
        try { return await _api.GetPlaceNameAsync(placeId, cookie) ?? $"Place {placeId}"; }
        catch { return $"Place {placeId}"; }
    }

    // ---------- saved targets ----------

    [RelayCommand]
    private void SaveTarget()
    {
        if (string.IsNullOrWhiteSpace(PlaceId) && string.IsNullOrWhiteSpace(TargetValue))
        {
            Append("Fill in the launch target first, then save it.");
            return;
        }
        var name = TargetName.Trim();
        if (name.Length == 0) name = $"{ModeNames[Math.Clamp(ModeIndex, 0, 3)]} {SavedTargets.Count + 1}";
        SavedTargets.Add(new SavedTarget { Name = name, ModeIndex = ModeIndex, PlaceId = PlaceId.Trim(), Value = TargetValue.Trim() });
        TargetName = "";
        SaveSettings();
        Append($"Saved target '{name}'.");
    }

    [RelayCommand]
    private void UseTarget(SavedTarget? t)
    {
        if (t == null) return;
        ModeIndex = t.ModeIndex;
        PlaceId = t.PlaceId;
        TargetValue = t.Value;
    }

    [RelayCommand]
    private void DeleteTarget(SavedTarget? t)
    {
        if (t == null) return;
        SavedTargets.Remove(t);
        SaveSettings();
    }

    // ---------- client windows ----------

    [RelayCommand] private void ShowClient(Account? a) { if (a is { Pid: not 0 }) WindowService.Show(a.Pid); }
    [RelayCommand] private void MinimizeClient(Account? a) { if (a is { Pid: not 0 }) WindowService.Minimize(a.Pid); }
    [RelayCommand] private void CloseClient(Account? a) { if (a != null) CloseClients(new[] { a }); }

    private List<int> LayoutPids() =>
        Accounts.Where(a => a.Pid != 0 && (IncludeMain || !a.IsMain)).Select(a => a.Pid).ToList();

    [RelayCommand]
    private void ApplyLayout(string? kind)
    {
        if (!Enum.TryParse<LayoutKind>(kind, out var k)) return;
        var pids = LayoutPids();
        if (pids.Count == 0) { Append("No running clients to arrange."); return; }
        WindowService.Arrange(k, pids, WorkAreaPixels());
        Append($"Arranged {pids.Count} window(s): {k}.");
    }

    [RelayCommand] private void MinimizeAll() { foreach (var pid in LayoutPids()) WindowService.Minimize(pid); }
    [RelayCommand] private void RestoreAll() { foreach (var pid in LayoutPids()) WindowService.Restore(pid); }

    private static Rect WorkAreaPixels()
    {
        var wa = SystemParameters.WorkArea;                       // device-independent units
        var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow);
        return new Rect(wa.X * dpi.DpiScaleX, wa.Y * dpi.DpiScaleY, wa.Width * dpi.DpiScaleX, wa.Height * dpi.DpiScaleY);
    }

    [RelayCommand] private void CloseSelected() => CloseClients(Accounts.Where(a => a.Selected));
    [RelayCommand] private void CloseAll() => CloseClients(Accounts.Where(a => !a.IsMain));   // MAIN is skipped

    private void CloseClients(IEnumerable<Account> list)
    {
        foreach (var a in list.ToList())
        {
            a.WantRunning = false;   // closed on purpose: do not auto-rejoin or alert
            if (a.Pid == 0) continue;
            try { using var p = Process.GetProcessById(a.Pid); p.Kill(); } catch { }
            _prev.Remove(a.Pid);
            a.Pid = 0;
            a.Status = "Closed";
        }
        SyncRunning();
    }

    // ---------- alerts + auto-rejoin ----------

    private Task AlertAsync(string message)
    {
        Append(message);
        return DiscordService.SendAsync(DiscordWebhook, DiscordUserId, "**Valiant Account Manager:** " + message);
    }

    [RelayCommand]
    private async Task TestDiscordAsync()
    {
        if (!DiscordService.IsValidWebhook(DiscordWebhook)) { Append("Enter a valid Discord webhook URL first."); return; }
        var ok = await DiscordService.SendAsync(DiscordWebhook, DiscordUserId, "**Valiant Account Manager:** test message - alerts are working.");
        Append(ok ? "Discord test message sent." : "Discord did not accept the test message. Check the webhook URL.");
    }

    private async Task RejoinAsync(Account a)
    {
        _rejoining.Add(a.Id);
        try
        {
            if (a.RejoinAttempts >= 5)
            {
                a.WantRunning = false;
                a.Status = "Gave up rejoining";
                await AlertAsync($"{a.Username}: could not rejoin after 5 tries, giving up.");
                return;
            }

            a.RejoinAttempts++;
            a.Status = $"Rejoining in 10s (try {a.RejoinAttempts}/5)";
            await Task.Delay(TimeSpan.FromSeconds(10));
            if (!a.WantRunning || !AutoRejoin || a.LastTarget == null) return;

            a.Status = "Rejoining...";
            var pid = await _launcher.LaunchAsync(a, a.LastTarget, CancellationToken.None);
            if (pid != 0)
            {
                a.Pid = pid;
                a.StartedAt = DateTime.Now;
                a.Status = $"Running (PID {pid})";
                Append($"{a.Username}: rejoined.");
                SyncRunning();
            }
        }
        catch (Exception ex)
        {
            a.Status = "Rejoin failed";
            Append($"{a.Username}: rejoin failed: {ex.Message}");
        }
        finally { _rejoining.Remove(a.Id); }
    }

    // ---------- live status (every 2 s) ----------

    private void Tick()
    {
        foreach (var a in Accounts)
        {
            if (a.Pid == 0) continue;
            var alive = false;
            try
            {
                using var p = Process.GetProcessById(a.Pid);
                alive = !p.HasExited && p.ProcessName.Equals("RobloxPlayerBeta", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            if (alive) continue;

            _prev.Remove(a.Pid);
            a.Pid = 0;
            if (a.WantRunning)   // it was not closed by us: crash, kick or the user closed the window
            {
                a.Status = AutoRejoin ? "Lost - rejoining..." : "Lost";
                if (!AutoRejoin) a.WantRunning = false;
                _ = AlertAsync($"{a.Username}'s Roblox client closed or crashed.");
            }
            else a.Status = "Closed";
        }

        if (AutoRejoin && !Busy)
        {
            foreach (var a in Accounts.Where(x => x.WantRunning && x.Pid == 0 && x.LastTarget != null && !_rejoining.Contains(x.Id)).ToList())
                _ = RejoinAsync(a);
        }

        UpdateMetrics();
        SyncRunning();
    }

    /// <summary>Per-client CPU (share of the whole PC) and memory (working set). GPU is not measured yet.</summary>
    private void UpdateMetrics()
    {
        var cores = Environment.ProcessorCount;
        double totalRam = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        double sumCpu = 0, sumMem = 0;

        foreach (var a in Accounts.Where(a => a.Pid != 0))
        {
            try
            {
                using var p = Process.GetProcessById(a.Pid);
                p.Refresh();
                var now = DateTime.UtcNow;
                var cpuTime = p.TotalProcessorTime;
                if (_prev.TryGetValue(a.Pid, out var prev))
                {
                    var dt = (now - prev.At).TotalSeconds;
                    if (dt > 0) a.CpuPercent = Math.Clamp((cpuTime - prev.Cpu).TotalSeconds / dt / cores * 100, 0, 100);
                }
                _prev[a.Pid] = (cpuTime, now);

                a.MemoryMb = p.WorkingSet64 / 1048576.0;
                a.MemoryPercent = totalRam > 0 ? p.WorkingSet64 / totalRam * 100 : 0;
                var up = DateTime.Now - a.StartedAt;
                a.Uptime = FormatUptime(up);
                if (up > TimeSpan.FromMinutes(3)) a.RejoinAttempts = 0;   // it stayed up, so the retry counter resets
                sumCpu += a.CpuPercent;
                sumMem += a.MemoryPercent;
            }
            catch { }
        }

        ClientsCpu = Math.Min(sumCpu, 100);
        ClientsMemPercent = Math.Min(sumMem, 100);

        (LoadLabel, LoadColor) = RunningCount == 0 ? ("Idle", "#6B6B6B")
            : ClientsCpu >= 70 ? ("Working flat out", "#E5484D")
            : ClientsCpu >= 40 ? ("Busy", "#F5A524")
            : ("Comfortable", "#3DD68C");
    }

    // ---------- live previews (only while Home is open) ----------

    private async Task PreviewTickAsync()
    {
        if (!PreviewsEnabled || Page != "Home" || _capturing) return;
        var jobs = Running.Where(a => a.Pid != 0).Select(a => (Account: a, a.Pid)).ToList();
        if (jobs.Count == 0) return;

        _capturing = true;
        try
        {
            var results = await Task.Run(() =>
            {
                var list = new List<(Account Account, PreviewService.Result Result, System.Windows.Media.Imaging.BitmapSource? Image)>();
                foreach (var (account, pid) in jobs)
                {
                    var r = PreviewService.Capture(WindowService.GetHandle(pid), 428, 240, out var img);
                    list.Add((account, r, img));
                }
                return list;
            });

            foreach (var (account, result, image) in results)
            {
                switch (result)
                {
                    case PreviewService.Result.Ok:
                        account.PreviewImage = image;
                        account.PreviewNote = "";
                        break;
                    case PreviewService.Result.Minimized:   // keep the last picture
                        if (account.PreviewImage == null) account.PreviewNote = "Minimized";
                        break;
                    default:
                        account.PreviewImage = null;
                        account.PreviewNote = "Preview unavailable";
                        break;
                }
            }
        }
        catch { }
        finally { _capturing = false; }
    }

    private void SyncRunning()
    {
        var want = Accounts.Where(a => a.Pid != 0).ToList();
        for (var i = Running.Count - 1; i >= 0; i--)
            if (!want.Contains(Running[i])) Running.RemoveAt(i);
        foreach (var a in want)
            if (!Running.Contains(a)) Running.Add(a);

        RunningCount = Running.Count;
        HomeTitle = RunningCount switch { 0 => "No accounts playing", 1 => "1 account playing", _ => $"{RunningCount} accounts playing" };
        HomeSubtitle = RunningCount == 0
            ? "Pick accounts, choose a target on the Launch tab, then press Launch."
            : AutoRejoin ? $"In {_activity}. Auto-rejoin is on, so dropped clients come back." : $"In {_activity}.";
    }

    private static string FormatUptime(TimeSpan t) =>
        t.TotalMinutes < 1 ? "<1m" : t.TotalHours < 1 ? $"{(int)t.TotalMinutes}m" : $"{(int)t.TotalHours}h {t.Minutes}m";

    private void Append(string message)
    {
        Log += $"[{DateTime.Now:HH:mm:ss}] {message}\n";
        if (Log.Length > 20000) Log = Log[^15000..];
    }
}
