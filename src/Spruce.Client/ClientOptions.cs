namespace Spruce.Client;

/// <summary>Where the client finds its data and how it reaches the helper. Defaults suit the installed app.</summary>
public sealed record ClientOptions
{
    /// <summary>catalog\tweaks and catalog\junk. The installer puts them next to CleanMyWindows.exe (the helper reads the same copy).</summary>
    public string CatalogDirectory { get; init; } = Path.Combine(AppContext.BaseDirectory, "catalog");

    /// <summary>Per-user data: history, the user's own journal, the 7-day cleanup hold, maintenance dates. %LocalAppData%\Clean My Windows.</summary>
    public string DataDirectory { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), Spruce.Core.ProductNames.DataFolderName);

    /// <summary>Sent in the helper hello.</summary>
    public string ClientVersion { get; init; } = typeof(ClientOptions).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    public string PipeName { get; init; } = Spruce.Ipc.IpcConstants.PipeName;

    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Days cleaned files stay in the holding folder (PLAN.md §5 rule 2).</summary>
    public int HoldDays { get; init; } = 7;

    /// <summary>Folders My Clutter looks through (large and old files, duplicates). Environment variables allowed.</summary>
    public IReadOnlyList<string> ClutterRoots { get; init; } =
    [
        @"%USERPROFILE%\Desktop", @"%USERPROFILE%\Documents", @"%USERPROFILE%\Downloads",
        @"%USERPROFILE%\Pictures", @"%USERPROFILE%\Videos", @"%USERPROFILE%\Music",
    ];

    /// <summary>Folders searched for similar photos.</summary>
    public IReadOnlyList<string> PhotoRoots { get; init; } =
        [@"%USERPROFILE%\Pictures", @"%USERPROFILE%\Desktop", @"%USERPROFILE%\Downloads"];

    /// <summary>The update feed (GitHub "latest release" API URL). Overridden per machine by the policy value
    /// HKLM\SOFTWARE\Policies\Spruce\Update FeedUrl, or per user by %LocalAppData%\Clean My Windows\update.json (Update.UpdateOptions).</summary>
    public string UpdateFeedUrl { get; init; } = Update.UpdateOptions.DefaultFeedUrl;

    public string SettingsPath => Path.Combine(DataDirectory, "settings.json");
    public string HistoryPath => Path.Combine(DataDirectory, "history.json");
    public string HoldingDirectory => Path.Combine(DataDirectory, "Holding");
    /// <summary>The journal of changes made here as the user (per-user tweaks, Store apps): undo data for them.</summary>
    public string JournalDirectory => Path.Combine(DataDirectory, "journal");
    public string MaintenanceDatesPath => Path.Combine(DataDirectory, "maintenance.json");
}
