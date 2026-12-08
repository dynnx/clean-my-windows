using CommunityToolkit.Mvvm.ComponentModel;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>What a My Tools card does when its button is pressed.</summary>
public enum ToolCardKind
{
    /// <summary>Goes to another page (Tweaks, Performance › Optimization).</summary>
    Navigate,
    /// <summary>Opens a panel inside My Tools.</summary>
    Panel,
    /// <summary>A third-party tool: Install through winget when missing, Launch when installed.</summary>
    External,
}

/// <summary>The card ids (also what <see cref="ToolsViewModel.OpenTool"/> takes).</summary>
public static class ToolIds
{
    public const string Tweaks = "tweaks";
    public const string CpuParker = "cpu-parker";
    public const string Debloat = "debloat";
    public const string Dns = "dns";
    public const string Repair = "repair";
    public const string Startup = "startup";
    public const string RestorePoint = "restore-point";
    public const string Hosts = "hosts";
    public const string Registry = "registry";
    public const string ShadowCopies = "shadow-copies";
    public const string Drive = "drive";

    // Third-party tools: the ids ISystemToolsService.GetExternalToolsAsync reports them with.
    public const string Autoruns = "autoruns";
    public const string Revo = "revo";
    public const string ProfileInspector = "nvidia-profile-inspector";
    public const string ParkControl = "parkcontrol";
}

/// <summary>
/// One card in the My Tools grid: a coloured badge with a line glyph (optional "New"), a title, two or three lines of
/// description, the drive pill where the tool acts on one drive, and one white button (Open / Scan / Install / Launch). Expert-only tools are shown locked, with the
/// reason, until Expert mode is on.
/// </summary>
public sealed partial class ToolCardViewModel : ObservableObject
{
    internal ToolCardViewModel(string id, ToolCardKind kind, string title, string description, string iconKey, string hue,
        string actionLabel, bool isNew = false, bool expertOnly = false, bool usesDrive = false)
    {
        Id = id;
        Kind = kind;
        Title = title;
        Description = description;
        IconKey = iconKey;
        Hue = hue;
        _baseAction = actionLabel;
        IsNew = isNew;
        ExpertOnly = expertOnly;
        UsesDrive = usesDrive;
    }

    private readonly string _baseAction;

    public string Id { get; }
    public ToolCardKind Kind { get; }
    public string Title { get; }
    public string Description { get; }
    /// <summary>A line glyph name (the app's Icons).</summary>
    public string IconKey { get; }
    /// <summary>The badge colour, "#RRGGBB".</summary>
    public string Hue { get; }
    public bool IsNew { get; }
    public bool ExpertOnly { get; }
    /// <summary>The card acts on one drive: it shows the drive pill ("C:\ ⌄"), which picks
    /// <see cref="ToolsViewModel.Drive"/>'s drive.</summary>
    public bool UsesDrive { get; }

    /// <summary>Expert-only and Expert mode is off: the button asks to turn it on first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionLabel), nameof(StatusText))]
    public partial bool IsLocked { get; set; }

    /// <summary>Third-party tools: what GetExternalToolsAsync said about it (null: not reported on this PC, or not read yet).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionLabel), nameof(StatusText), nameof(IsInstalled), nameof(CanAct))]
    public partial ExternalTool? External { get; set; }

    /// <summary>Installing or launching.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAct), nameof(StatusText))]
    public partial bool IsBusy { get; set; }

    /// <summary>Install progress 0..1.</summary>
    [ObservableProperty] public partial double Progress { get; set; }

    /// <summary>The third-party tool list has been read (until then their buttons wait).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAct), nameof(StatusText), nameof(ActionLabel))]
    public partial bool IsReady { get; set; } = true;

    public bool IsInstalled => External?.Installed == true;

    /// <summary>The pill's label.</summary>
    public string ActionLabel => IsLocked ? L.T("ToolsUnlock")
        : Kind == ToolCardKind.External ? (IsInstalled ? L.T("ToolsLaunch") : L.T("Install"))
        : _baseAction;

    /// <summary>The button can be pressed.</summary>
    public bool CanAct => !IsBusy && (Kind != ToolCardKind.External || (IsReady && External is not null));

    /// <summary>A short line over the button: locked, installing, installed, not available.</summary>
    public string? StatusText =>
        IsLocked ? L.T("ToolsExpertLocked")
        : Kind != ToolCardKind.External ? null
        : !IsReady ? L.T("ToolsChecking")
        : IsBusy && !IsInstalled ? L.T("ToolsInstalling", Format.Percent(Progress))
        : External is null ? L.T("ToolsNotOffered")
        : External.Installed ? L.T("Installed")
        : External.Note;

    partial void OnProgressChanged(double value) => OnPropertyChanged(nameof(StatusText));

    /// <summary>Search: the title or description contains every word typed.</summary>
    public bool Matches(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.All(w => Title.Contains(w, StringComparison.CurrentCultureIgnoreCase) || Description.Contains(w, StringComparison.CurrentCultureIgnoreCase));
    }
}
