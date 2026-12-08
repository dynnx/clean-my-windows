using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels.Tools;

namespace Spruce.Presentation.ViewModels;

/// <summary>
/// My Tools: a searchable grid of tool cards. Each card goes to another page (Windows settings → Tweaks, Startup items →
/// Performance › Optimization), opens a panel inside this page (CPU Parker, debloat presets, DNS, System Repair, drive
/// check & optimize, restore point, hosts file, and in Expert mode the registry cleaner and shadow copies), or installs / launches a third-party
/// tool. Not a scan → run module (no flow). Everything a panel changes goes through the services, which record it for
/// undo and make a restore point first where it touches system settings.
/// </summary>
public sealed partial class ToolsViewModel : ModuleViewModelBase
{
    private readonly List<ToolCardViewModel> _all;
    private readonly Dictionary<string, ToolPanelViewModel> _panels;
    private string? _afterExpert;

    public ToolsViewModel(ModuleContext context) : base(ModuleId.Tools, context, withFlow: false)
    {
        CpuParker = new CpuParkerViewModel(this);
        Debloat = new DebloatViewModel(this);
        Dns = new DnsToolViewModel(this);
        Repair = new RepairToolViewModel(this);
        RestorePoint = new RestorePointToolViewModel(this);
        Hosts = new HostsToolViewModel(this);
        Registry = new RegistryToolViewModel(this);
        ShadowCopies = new ShadowCopiesToolViewModel(this);
        Drive = new DriveToolViewModel(this);
        _panels = new ToolPanelViewModel[] { CpuParker, Debloat, Dns, Repair, Drive, RestorePoint, Hosts, Registry, ShadowCopies }.ToDictionary(p => p.Id);

        _all =
        [
            new(ToolIds.Tweaks, ToolCardKind.Navigate, L.T("ToolTweaksTitle"), L.T("ToolTweaksDesc"), "tweaks", "#8B5CF6", L.T("Open")),
            new(ToolIds.CpuParker, ToolCardKind.Panel, L.T("ToolCpuTitle"), L.T("ToolCpuDesc"), "cpu", "#F97316", L.T("Open"), isNew: true),
            new(ToolIds.Debloat, ToolCardKind.Panel, L.T("ToolDebloatTitle"), L.T("ToolDebloatDesc"), "start", "#3B82F6", L.T("Open"), isNew: true),
            new(ToolIds.Dns, ToolCardKind.Panel, L.T("ToolDnsTitle"), L.T("ToolDnsDesc"), "globe", "#06B6D4", L.T("Open"), isNew: true),
            new(ToolIds.Repair, ToolCardKind.Panel, L.T("ToolRepairTitle"), L.T("ToolRepairDesc"), "shield", "#22C55E", L.T("Open")),
            new(ToolIds.Drive, ToolCardKind.Panel, L.T("ToolDriveTitle"), L.T("ToolDriveDesc"), "disk", "#10B981", L.T("Scan"), isNew: true, usesDrive: true),
            new(ToolIds.Startup, ToolCardKind.Navigate, L.T("ToolStartupTitle"), L.T("ToolStartupDesc"), "startup", "#EAB308", L.T("Open")),
            new(ToolIds.RestorePoint, ToolCardKind.Panel, L.T("ToolRestoreTitle"), L.T("ToolRestoreDesc"), "undo", "#14B8A6", L.T("Open")),
            new(ToolIds.Hosts, ToolCardKind.Panel, L.T("ToolHostsTitle"), L.T("ToolHostsDesc"), "file", "#6366F1", L.T("Open")),
            new(ToolIds.Registry, ToolCardKind.Panel, L.T("ToolRegistryTitle"), L.T("ToolRegistryDesc"), "archive", "#EF4444", L.T("Scan"), expertOnly: true),
            new(ToolIds.ShadowCopies, ToolCardKind.Panel, L.T("ToolShadowTitle"), L.T("ToolShadowDesc"), "clock", "#EC4899", L.T("Open"), expertOnly: true),
            new(ToolIds.Autoruns, ToolCardKind.External, L.T("ToolAutorunsTitle"), L.T("ToolAutorunsDesc"), "power", "#0EA5E9", L.T("Install")) { IsReady = false },
            new(ToolIds.Revo, ToolCardKind.External, L.T("ToolRevoTitle"), L.T("ToolRevoDesc"), "trash", "#F43F5E", L.T("Install")) { IsReady = false },
            new(ToolIds.ProfileInspector, ToolCardKind.External, L.T("ToolInspectorTitle"), L.T("ToolInspectorDesc"), "game", "#84CC16", L.T("Install")) { IsReady = false },
            new(ToolIds.ParkControl, ToolCardKind.External, L.T("ToolParkControlTitle"), L.T("ToolParkControlDesc"), "performance", "#F59E0B", L.T("Install")) { IsReady = false },
        ];
        context.Preferences.PropertyChanged += OnPreferencesChanged;
        UpdateLocks();
        Filter();
    }

    internal ModuleContext ToolContext => Context;

    /// <summary>The main window is on screen (not minimised or in the tray). The page keeps it up to date; live
    /// refreshes (CPU Parker) make no reads while it is false.</summary>
    public bool IsWindowShown { get; set; } = true;

    /// <summary>The live refresh waits with this (tests replace it).</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

    public CpuParkerViewModel CpuParker { get; }
    public DebloatViewModel Debloat { get; }
    public DnsToolViewModel Dns { get; }
    public RepairToolViewModel Repair { get; }
    public RestorePointToolViewModel RestorePoint { get; }
    public HostsToolViewModel Hosts { get; }
    public RegistryToolViewModel Registry { get; }
    public ShadowCopiesToolViewModel ShadowCopies { get; }
    /// <summary>Check &amp; optimize drive; its drive list also feeds the drive pill on every card that acts on a drive.</summary>
    public DriveToolViewModel Drive { get; }

    /// <summary>Every card, in grid order.</summary>
    public IReadOnlyList<ToolCardViewModel> AllCards => _all;

    /// <summary>The cards the search lets through.</summary>
    public ObservableCollection<ToolCardViewModel> Cards { get; } = [];

    [ObservableProperty] public partial string SearchText { get; set; } = "";

    /// <summary>The search matches no card.</summary>
    public bool HasNoResults => Cards.Count == 0;

    /// <summary>The open panel's id; null = the grid shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToolOpen), nameof(OpenPanel), nameof(OpenTitle))]
    public partial string? OpenToolId { get; set; }

    public bool IsToolOpen => OpenToolId is not null;
    public ToolPanelViewModel? OpenPanel => OpenToolId is { } id ? _panels.GetValueOrDefault(id) : null;
    public string OpenTitle => OpenToolId is { } id ? _all.FirstOrDefault(c => c.Id == id)?.Title ?? "" : "";

    /// <summary>"Turn on Expert mode?" (a locked card was pressed).</summary>
    [ObservableProperty] public partial bool IsExpertConfirmOpen { get; set; }

    /// <summary>A third-party install or launch result.</summary>
    [ObservableProperty] public partial string? Message { get; set; }

    public bool ExpertMode => Context.Preferences.ExpertMode;

    public ToolCardViewModel? Card(string id) => _all.FirstOrDefault(c => c.Id == id);

    partial void OnSearchTextChanged(string value) => Filter();

    private void Filter()
    {
        var q = SearchText.Trim();
        var shown = q.Length == 0 ? _all : _all.Where(c => c.Matches(q)).ToList();
        if (Cards.SequenceEqual(shown)) return;
        Cards.Clear();
        foreach (var c in shown) Cards.Add(c);
        OnPropertyChanged(nameof(HasNoResults));
    }

    protected override Task OnFirstActivateAsync() => Task.WhenAll(LoadExternalAsync(), Drive.LoadDrivesAsync());

    /// <summary>Reads which third-party tools are installed.</summary>
    public async Task LoadExternalAsync()
    {
        var cards = _all.Where(c => c.Kind == ToolCardKind.External).ToList();
        try
        {
            var tools = await Context.Services.Tools.GetExternalToolsAsync(CancellationToken.None);
            foreach (var c in cards) c.External = tools.FirstOrDefault(t => string.Equals(t.Id, c.Id, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
        finally { foreach (var c in cards) c.IsReady = true; }
    }

    // ---------- opening and closing ----------

    /// <summary>The card's button.</summary>
    [RelayCommand]
    private async Task ActivateAsync(ToolCardViewModel? card)
    {
        if (card is null || !card.CanAct) return;
        if (card.IsLocked) { AskExpert(card.Id); return; }
        switch (card.Kind)
        {
            case ToolCardKind.Navigate:
                Sound.Play(SoundEvent.Tock);
                if (card.Id == ToolIds.Tweaks) Context.Navigation.GoTo(ModuleId.Tweaks);
                else if (card.Id == ToolIds.Startup) Context.Navigation.GoTo(ModuleId.Performance, StartupTab);
                break;
            case ToolCardKind.Panel:
                await OpenPanelAsync(card.Id);
                break;
            case ToolCardKind.External:
                if (card.IsInstalled) await LaunchAsync(card);
                else await InstallAsync(card);
                break;
        }
    }

    /// <summary>The Performance tab that lists startup apps.</summary>
    public const string StartupTab = "optimization";

    /// <summary>Opens a tool by card id, as its button would (the screenshot tour uses this). A locked Expert tool asks
    /// to turn Expert mode on first; a third-party tool is never installed or launched from here.</summary>
    public void OpenTool(string id)
    {
        var card = Card(id);
        if (card is null || card.Kind == ToolCardKind.External) return;
        _ = ActivateAsync(card);
    }

    /// <summary>Back to the grid.</summary>
    public void CloseTool()
    {
        if (OpenToolId is null) return;
        OpenPanel?.Closed();
        OpenToolId = null;
        Sound.Play(SoundEvent.Close);
    }

    [RelayCommand]
    private void Close() => CloseTool();

    private async Task OpenPanelAsync(string id)
    {
        if (!_panels.TryGetValue(id, out var panel)) return;
        if (OpenToolId == id) return;
        OpenPanel?.Closed();
        OpenToolId = id;
        Sound.Play(SoundEvent.Open);
        await panel.OpenedAsync();
    }

    /// <summary>Navigation into My Tools with a tool id opens that tool; "" or null shows the grid.</summary>
    public override void ShowSub(string? sub)
    {
        if (string.IsNullOrEmpty(sub)) { CloseTool(); return; }
        OpenTool(sub);
    }

    // ---------- Expert mode ----------

    private void AskExpert(string? then)
    {
        _afterExpert = then;
        IsExpertConfirmOpen = true;
        Sound.Play(SoundEvent.Open);
    }

    /// <summary>A panel needs Expert mode for an action (the timer fix): asks to turn it on.</summary>
    internal void RequestExpert() => AskExpert(null);

    [RelayCommand]
    private async Task ConfirmExpertAsync()
    {
        IsExpertConfirmOpen = false;
        Context.Preferences.ExpertMode = true;
        var then = _afterExpert;
        _afterExpert = null;
        if (then is not null && Card(then) is { IsLocked: false } card) await ActivateAsync(card);
    }

    [RelayCommand]
    private void CancelExpert()
    {
        IsExpertConfirmOpen = false;
        _afterExpert = null;
        Sound.Play(SoundEvent.Close);
    }

    private void OnPreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PreferencesViewModel.ExpertMode)) return;
        UpdateLocks();
        OnPropertyChanged(nameof(ExpertMode));
        CpuParker.NotifyExpert();
        Registry.NotifyExpert();
        ShadowCopies.NotifyExpert();
        // An Expert tool doesn't stay open once Expert mode is off.
        if (!ExpertMode && OpenToolId is { } id && Card(id) is { ExpertOnly: true }) CloseTool();
    }

    private void UpdateLocks()
    {
        foreach (var c in _all) c.IsLocked = c.ExpertOnly && !ExpertMode;
    }

    // ---------- third-party tools ----------

    private async Task InstallAsync(ToolCardViewModel card)
    {
        if (card.External is not { } tool) return;
        if (Context.Helper?.BlocksActions == true) { await Context.Helper.RequestAsync(); return; }
        card.IsBusy = true;
        card.Progress = 0;
        Message = null;
        Sound.Play(SoundEvent.Tock);
        try
        {
            var result = await Context.Services.Apps.InstallAsync([tool.CatalogId], new UiProgress<RunProgress>(p => card.Progress = p.Fraction), CancellationToken.None);
            if (result.Failed == 0 && result.Succeeded > 0)
            {
                card.External = tool with { Installed = true };
                Message = UserMessages.Success(L.T("ToolsInstalled", tool.Name));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                Message = UserMessages.Failure(result.Message ?? L.T("ToolsInstallFailed", tool.Name));
                Sound.Play(SoundEvent.Error);
            }
            await RefreshExternalAsync(card);
        }
        catch (Exception e)
        {
            Message = HelperNoticeViewModel.Fail(Context.Helper, e, ModuleId.Tools);
            Sound.Play(SoundEvent.Error);
        }
        finally
        {
            card.IsBusy = false;
            card.Progress = 0;
        }
    }

    /// <summary>Reads the tool's state again after an install (winget may have put it somewhere the list finds).</summary>
    private async Task RefreshExternalAsync(ToolCardViewModel card)
    {
        try
        {
            var tools = await Context.Services.Tools.GetExternalToolsAsync(CancellationToken.None);
            if (tools.FirstOrDefault(t => string.Equals(t.Id, card.Id, StringComparison.OrdinalIgnoreCase)) is { } fresh)
                card.External = fresh;
        }
        catch (Exception e) { UserMessages.Error(e); }
    }

    private async Task LaunchAsync(ToolCardViewModel card)
    {
        if (card.External is not { } tool) return;
        card.IsBusy = true;
        Message = null;
        try
        {
            var result = await Context.Services.Tools.LaunchExternalToolAsync(tool.Id, CancellationToken.None);
            if (result.Failed > 0)
            {
                Message = UserMessages.Failure(result.Message ?? L.T("ToolsLaunchFailed", tool.Name));
                Sound.Play(SoundEvent.Error);
            }
            else Sound.Play(SoundEvent.Open);
        }
        catch (Exception e)
        {
            Message = UserMessages.Error(e);
            Sound.Play(SoundEvent.Error);
        }
        finally { card.IsBusy = false; }
    }
}
