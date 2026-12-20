namespace ValiantAccountManager.Models;

public sealed class SavedTarget
{
    public string Name { get; set; } = "";
    public int ModeIndex { get; set; }
    public string PlaceId { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class AppSettings
{
    public string DiscordWebhook { get; set; } = "";
    public string DiscordUserId { get; set; } = "";
    public bool AutoRejoin { get; set; }
    public bool PreviewsEnabled { get; set; } = true;
    public bool IncludeMain { get; set; }
    public bool SpreadServers { get; set; }

    // Launch form, remembered between runs.
    public int ModeIndex { get; set; }
    public string PlaceId { get; set; } = "";
    public string TargetValue { get; set; } = "";
    public int StaggerSeconds { get; set; } = 4;

    public List<SavedTarget> SavedTargets { get; set; } = new();
}
