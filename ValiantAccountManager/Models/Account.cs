using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using ValiantAccountManager.Services;

namespace ValiantAccountManager.Models;

public partial class Account : ObservableObject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Username { get; set; } = "";
    public long UserId { get; set; }

    /// <summary>.ROBLOSECURITY session cookie. Full account access: never log it or send it anywhere.</summary>
    public string Cookie { get; set; } = "";

    /// <summary>The account you play on. Left out of bulk actions unless you tick it.</summary>
    [ObservableProperty] private bool _isMain;

    // ---- runtime-only state (never saved) ----
    [ObservableProperty] [property: JsonIgnore] private bool _selected;
    [ObservableProperty] [property: JsonIgnore] private string _status = "Idle";
    [ObservableProperty] [property: JsonIgnore] private int _pid;
    [ObservableProperty] [property: JsonIgnore] private double _cpuPercent;
    [ObservableProperty] [property: JsonIgnore] private double _memoryMb;
    [ObservableProperty] [property: JsonIgnore] private double _memoryPercent;
    [ObservableProperty] [property: JsonIgnore] private string _uptime = "";
    [ObservableProperty] [property: JsonIgnore] private string _activity = "";
    [ObservableProperty] [property: JsonIgnore] private System.Windows.Media.ImageSource? _previewImage;
    [ObservableProperty] [property: JsonIgnore] private string _previewNote = "Starting...";
    [ObservableProperty] [property: JsonIgnore] private string? _avatarUrl;

    [JsonIgnore] public DateTime StartedAt { get; set; }
    [JsonIgnore] public bool WantRunning { get; set; }
    [JsonIgnore] public int RejoinAttempts { get; set; }
    [JsonIgnore] public LaunchTarget? LastTarget { get; set; }
    [JsonIgnore] public string Initial => string.IsNullOrEmpty(Username) ? "?" : Username[..1].ToUpperInvariant();
}
