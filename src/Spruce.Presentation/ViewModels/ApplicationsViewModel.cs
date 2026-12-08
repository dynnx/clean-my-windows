using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

public sealed partial class ApplicationsViewModel : ModuleViewModelBase
{
    public ApplicationsViewModel(ModuleContext context) : base(ModuleId.Applications, context)
    {
        var apps = context.Services.Apps;
        Uninstaller = new UninstallerViewModel(apps, context.Sound, context.Clock);
        Updater = new UpdaterViewModel(apps, context.Sound);
        BuiltIn = new BuiltInAppsViewModel(apps, context.Sound);
        Layout = new Win11LayoutViewModel(context.Services.Tweaks, context.Services.Tools, context.Sound, context.Helper);
        Features = new FeaturesViewModel(apps, context.Sound, context.Helper);
    }

    public override IReadOnlyList<TabItem> Tabs { get; } =
    [
        new("", L.T("TabOverview")), new("uninstaller", L.T("AppsTabUninstaller")), new("updater", L.T("AppsTabUpdater")),
        new("builtin", L.T("AppsTabBuiltIn")), new("features", L.T("AppsTabFeatures")),
    ];

    public UninstallerViewModel Uninstaller { get; }
    public UpdaterViewModel Updater { get; }
    public BuiltInAppsViewModel BuiltIn { get; }
    /// <summary>The "Windows 11 layout" strip on the Built-in apps tab: classic right-click menu, taskbar on the left.</summary>
    public Win11LayoutViewModel Layout { get; }
    public FeaturesViewModel Features { get; }

    protected override Task OnTabSelectedAsync(string tab) => tab switch
    {
        "uninstaller" => Uninstaller.LoadAsync(),
        "updater" => Updater.LoadAsync(),
        "builtin" => Task.WhenAll(BuiltIn.LoadAsync(), Layout.LoadAsync()),
        "features" => Features.LoadAsync(),
        _ => Task.CompletedTask,
    };

    /// <summary>A result card's "Review" link: card key = tab key (uninstaller, updater, builtin…).</summary>
    [RelayCommand]
    private void OpenTool(string? key)
    {
        if (key is not null && Tabs.Any(t => t.Key == key)) SelectedTab = key;
    }
}

public enum AppSort { Name, Size, LastUsed }

public sealed partial class UninstallerViewModel(IAppsService service, ISoundService sound, IClock clock) : ObservableObject
{
    private List<InstalledApp> _all = [];

    public ObservableCollection<InstalledApp> VisibleApps { get; } = [];
    public ObservableCollection<Selectable<AppLeftover>> Leftovers { get; } = [];

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial AppSort Sort { get; set; } = AppSort.Name;
    /// <summary>null = all sources.</summary>
    [ObservableProperty] public partial AppSource? SourceFilter { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UninstallCommand))]
    [NotifyPropertyChangedFor(nameof(SelectedLastUsedText), nameof(SelectedSizeText))]
    public partial InstalledApp? SelectedApp { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UninstallCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    public string? SelectedLastUsedText => SelectedApp?.LastUsed is { } d ? L.T("AppsLastUsed", Format.Ago(d, clock.Now)) : SelectedApp is null ? null : L.T("AppsNeverUsed");
    public string? SelectedSizeText => SelectedApp is null ? null : Format.Bytes(SelectedApp.SizeBytes);
    /// <summary>Ticked leftovers that may be removed (a leftover with a NotRemovableReason never counts).</summary>
    public IReadOnlyList<AppLeftover> SelectedLeftovers => Leftovers.Where(l => l.IsSelected && l.Model.NotRemovableReason is null).Select(l => l.Model).ToList();
    public long LeftoverBytes => SelectedLeftovers.Sum(l => l.SizeBytes);
    public string LeftoverText => Format.Bytes(LeftoverBytes);
    public string TotalText => L.Plural("AppsTotal", _all.Count, Format.Bytes(_all.Sum(a => a.SizeBytes)));

    partial void OnSearchTextChanged(string value) => Rebuild();
    partial void OnSortChanged(AppSort value) => Rebuild();
    partial void OnSourceFilterChanged(AppSource? value) => Rebuild();
    partial void OnSelectedAppChanged(InstalledApp? value) => _ = LoadLeftoversAsync(value);

    public async Task LoadAsync()
    {
        if (_all.Count > 0) return;
        IsLoading = true;
        try { _all = (await service.GetInstalledAsync(CancellationToken.None)).ToList(); Rebuild(); }
        catch (Exception e) { Message = UserMessages.Error(e); }
        finally { IsLoading = false; OnPropertyChanged(nameof(TotalText)); }
    }

    private void Rebuild()
    {
        IEnumerable<InstalledApp> q = _all;
        var s = SearchText.Trim();
        if (s.Length > 0) q = q.Where(a => a.Name.Contains(s, StringComparison.OrdinalIgnoreCase) || a.Publisher.Contains(s, StringComparison.OrdinalIgnoreCase));
        if (SourceFilter is { } src) q = q.Where(a => a.Source == src);
        q = Sort switch
        {
            AppSort.Size => q.OrderByDescending(a => a.SizeBytes),
            AppSort.LastUsed => q.OrderBy(a => a.LastUsed ?? DateTimeOffset.MinValue),
            _ => q.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase),
        };
        VisibleApps.Clear();
        foreach (var a in q) VisibleApps.Add(a);
    }

    private async Task LoadLeftoversAsync(InstalledApp? app)
    {
        Leftovers.Clear();
        if (app is null) return;
        try
        {
            var list = await service.GetLeftoversAsync(app.Id, CancellationToken.None);
            if (SelectedApp != app) return;
            foreach (var l in list)
            {
                var row = new Selectable<AppLeftover>(l, l.Selected, canSelect: l.NotRemovableReason is null);
                row.PropertyChanged += (_, _) => { OnPropertyChanged(nameof(LeftoverBytes)); OnPropertyChanged(nameof(LeftoverText)); };
                Leftovers.Add(row);
            }
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
        OnPropertyChanged(nameof(LeftoverBytes));
        OnPropertyChanged(nameof(LeftoverText));
    }

    /// <summary>Ticks every leftover that can be removed (or clears them all); refused ones are skipped.</summary>
    [RelayCommand]
    private void SelectAllLeftovers(bool? select)
    {
        foreach (var l in Leftovers) l.IsSelected = (select ?? true) && l.CanSelect;
    }

    private bool CanUninstall() => SelectedApp is not null && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanUninstall))]
    private async Task UninstallAsync()
    {
        var app = SelectedApp;
        if (app is null) return;
        IsBusy = true;
        Progress = 0;
        sound.Play(SoundEvent.Sweep);
        try
        {
            var leftovers = SelectedLeftovers.Select(l => l.Id).ToList();
            var bytes = app.SizeBytes + LeftoverBytes;
            await service.UninstallAsync(app.Id, leftovers, new UiProgress<double>(p => Progress = p), CancellationToken.None);
            _all.Remove(app);
            SelectedApp = null;
            Rebuild();
            Message = UserMessages.Success(L.T("AppsRemoved", app.Name, Format.Bytes(bytes)));
            sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { Message = UserMessages.Error(e); sound.Play(SoundEvent.Error); }
        finally { IsBusy = false; Progress = 0; OnPropertyChanged(nameof(TotalText)); }
    }
}

public sealed partial class UpdaterViewModel(IAppsService service, ISoundService sound) : ObservableObject
{
    public ObservableCollection<Selectable<AppUpdate>> Updates { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateSelectedCommand), nameof(UpdateAllCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    public int SelectedCount => Updates.Count(u => u.IsSelected);
    public string SummaryText => Updates.Count == 0 ? L.T("AppsAllUpToDate") : L.Plural("AppsUpdatesAvailable", Updates.Count);

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Updates.Clear();
            foreach (var u in await service.GetUpdatesAsync(CancellationToken.None))
            {
                var row = new Selectable<AppUpdate>(u, true);
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(row.IsSelected)) { OnPropertyChanged(nameof(SelectedCount)); UpdateSelectedCommand.NotifyCanExecuteChanged(); } };
                Updates.Add(row);
            }
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(SummaryText));
            UpdateSelectedCommand.NotifyCanExecuteChanged();
            UpdateAllCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanUpdateSelected() => !IsBusy && SelectedCount > 0;
    private bool CanUpdateAll() => !IsBusy && Updates.Count > 0;

    [RelayCommand(CanExecute = nameof(CanUpdateSelected))]
    private Task UpdateSelectedAsync() => RunAsync(Updates.Where(u => u.IsSelected).ToList());

    [RelayCommand(CanExecute = nameof(CanUpdateAll))]
    private Task UpdateAllAsync() => RunAsync(Updates.ToList());

    private async Task RunAsync(List<Selectable<AppUpdate>> rows)
    {
        if (rows.Count == 0) return;
        IsBusy = true;
        sound.Play(SoundEvent.Sweep);
        foreach (var r in rows) r.Status = L.T("StatusWaiting");
        try
        {
            var res = await service.UpdateAsync(rows.Select(r => r.Model.Id).ToList(), new UiProgress<RunProgress>(p =>
            {
                var row = rows.FirstOrDefault(r => r.Model.Id == p.CardKey);
                if (row is null) return;
                row.Progress = p.Fraction;
                row.Status = p.Fraction >= 1 ? L.T("StatusUpdated") : L.T("StatusUpdating");
            }), CancellationToken.None);
            foreach (var r in rows) Updates.Remove(r);
            Message = UserMessages.Success(L.Plural("AppsUpdated", res.Succeeded));
            sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { Message = UserMessages.Error(e); sound.Play(SoundEvent.Error); }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(SummaryText));
        }
    }
}

public sealed partial class BuiltInAppsViewModel(IAppsService service, ISoundService sound) : ObservableObject
{
    public ObservableCollection<Selectable<BuiltInApp>> Apps { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    public int SelectedCount => Apps.Count(a => a.IsSelected && a.Model.Installed);

    public async Task LoadAsync()
    {
        if (Apps.Count > 0) return;
        try
        {
            foreach (var a in await service.GetBuiltInAppsAsync(CancellationToken.None))
            {
                var row = new Selectable<BuiltInApp>(a, a.Installed && a.Recommended);
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(row.IsSelected)) { OnPropertyChanged(nameof(SelectedCount)); RemoveSelectedCommand.NotifyCanExecuteChanged(); } };
                Apps.Add(row);
            }
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
        OnPropertyChanged(nameof(SelectedCount));
        RemoveSelectedCommand.NotifyCanExecuteChanged();
    }

    private bool CanRemove() => !IsBusy && SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveSelectedAsync()
    {
        var picked = Apps.Where(a => a.IsSelected && a.Model.Installed).ToList();
        IsBusy = true;
        sound.Play(SoundEvent.Sweep);
        try
        {
            var r = await service.RemoveBuiltInAsync(picked.Select(a => a.Model.Id).ToList(), new UiProgress<double>(p => Progress = p), CancellationToken.None);
            foreach (var a in picked) { a.Model = a.Model with { Installed = false }; a.IsSelected = false; a.Status = L.T("StatusRemoved"); }
            Message = UserMessages.Success(L.Plural("AppsBuiltInRemoved", r.Succeeded));
            sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { Message = UserMessages.Error(e); sound.Play(SoundEvent.Error); }
        finally { IsBusy = false; Progress = 0; OnPropertyChanged(nameof(SelectedCount)); }
    }

    [RelayCommand]
    private async Task ReinstallAsync(Selectable<BuiltInApp>? row)
    {
        if (row is null || row.Model.Installed) return;
        row.Status = L.T("StatusReinstalling");
        try
        {
            await service.ReinstallBuiltInAsync(row.Model.Id, CancellationToken.None);
            row.Model = row.Model with { Installed = true };
            row.Status = L.T("StatusReinstalled");
            sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { row.Status = null; Message = UserMessages.Error(e); sound.Play(SoundEvent.Error); }
    }
}

/// <summary>One switch of the Windows 11 layout strip: a catalog toggle read and changed through ITweakService.</summary>
public sealed partial class Win11LayoutSwitchViewModel : ObservableObject
{
    private readonly Win11LayoutViewModel _owner;

    internal Win11LayoutSwitchViewModel(string tweakId, string name, string description, Win11LayoutViewModel owner)
    {
        TweakId = tweakId;
        Name = name;
        Description = description;
        _owner = owner;
    }

    public string TweakId { get; }
    public string Name { get; }
    public string Description { get; }

    /// <summary>What Windows has now (as last read or applied).</summary>
    public bool Current { get; private set; }

    /// <summary>False until the setting was read on this PC (or when it couldn't be): the switch can't be changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnreadNote))]
    public partial bool CanChange { get; private set; }

    public string? UnreadNote => CanChange ? null : L.T("SettingUnread");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending))]
    public partial bool IsOn { get; set; }

    public bool IsPending => CanChange && IsOn != Current;

    partial void OnIsOnChanged(bool value)
    {
        if (!CanChange && value != Current) { IsOn = Current; return; } // gate: revert silently
        _owner.OnChanged();
    }

    internal void Read(TweakInfo? t)
    {
        Current = t is { Known: true, IsOn: true };
        CanChange = t is { Known: true };
        IsOn = Current;
        OnPropertyChanged(nameof(IsPending));
    }

    internal void Commit() { Current = IsOn; OnPropertyChanged(nameof(IsPending)); }
    internal void Discard() => IsOn = Current;
}

/// <summary>
/// "Windows 11 layout" on Applications › Built-in apps: the classic right-click menu (<c>context.classic-menu</c>) and
/// left taskbar alignment (<c>taskbar.align-left</c>). Read with the same detect as the Tweaks page (by id where the
/// service can, else the Tweaks list) and applied as ONE ITweakService run, so the history has one undoable entry for
/// both. Hidden when neither setting exists here (Windows 10: both are Windows 11 only in the catalog).
/// </summary>
public sealed partial class Win11LayoutViewModel : ObservableObject
{
    public const string ClassicMenuId = "context.classic-menu", TaskbarLeftId = "taskbar.align-left";

    private readonly ITweakService _tweaks;
    private readonly ISystemToolsService _tools;
    private readonly ISoundService _sound;
    private readonly HelperNoticeViewModel? _helper;
    private bool _loaded;

    public Win11LayoutViewModel(ITweakService tweaks, ISystemToolsService tools, ISoundService sound, HelperNoticeViewModel? helper = null)
    {
        _tweaks = tweaks;
        _tools = tools;
        _sound = sound;
        _helper = helper;
        ClassicMenu = new Win11LayoutSwitchViewModel(ClassicMenuId, L.T("AppsLayoutClassicMenu"), L.T("AppsLayoutClassicMenuSub"), this);
        TaskbarLeft = new Win11LayoutSwitchViewModel(TaskbarLeftId, L.T("AppsLayoutTaskbarLeft"), L.T("AppsLayoutTaskbarLeftSub"), this);
    }

    public Win11LayoutSwitchViewModel ClassicMenu { get; }
    public Win11LayoutSwitchViewModel TaskbarLeft { get; }
    public IReadOnlyList<Win11LayoutSwitchViewModel> Switches => [ClassicMenu, TaskbarLeft];

    /// <summary>False until read, and when this PC has neither setting (Windows 10): the page hides the strip.</summary>
    [ObservableProperty] public partial bool IsAvailable { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool RestartNeeded { get; set; }

    public bool HasPending => Switches.Any(s => s.IsPending);

    public async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            string[] ids = [ClassicMenuId, TaskbarLeftId];
            var found = await _tools.GetTweaksByIdAsync(ids, CancellationToken.None)
                ?? await _tweaks.GetTweaksAsync(CancellationToken.None);
            var byId = found.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
            foreach (var s in Switches) s.Read(byId.GetValueOrDefault(s.TweakId));
            IsAvailable = ids.Any(byId.ContainsKey);
        }
        catch (Exception e) { _loaded = false; Message = UserMessages.Error(e); }
        OnChanged();
    }

    internal void OnChanged()
    {
        OnPropertyChanged(nameof(HasPending));
        ApplyCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
    }

    private bool CanApply() => !IsBusy && HasPending;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var pending = Switches.Where(s => s.IsPending).ToList();
        IsBusy = true;
        _sound.Play(SoundEvent.Sweep);
        try
        {
            var r = await _tweaks.ApplyAsync(pending.Select(s => new TweakChange(s.TweakId, s.IsOn)).ToList(),
                new UiProgress<double>(p => Progress = p), CancellationToken.None);
            var failed = r.FailedIds.ToHashSet();
            foreach (var s in pending) { if (failed.Contains(s.TweakId)) s.Discard(); else s.Commit(); }
            RestartNeeded |= r.RestartNeeded;
            Message = r.Failed == 0
                ? UserMessages.Success(L.Plural("AppsLayoutChanged", r.Applied) + (RestartNeeded ? L.T("RestartToFinish") : ""))
                : UserMessages.Failure(L.T("AppsLayoutFailed", Format.Num(r.Applied), Format.Num(r.Failed)));
            _sound.Play(r.Failed == 0 ? SoundEvent.Done : SoundEvent.Error);
        }
        catch (Exception e)
        {
            foreach (var s in pending) s.Discard();
            Message = HelperNoticeViewModel.Fail(_helper, e, ModuleId.Applications);
            _sound.Play(SoundEvent.Error);
        }
        finally { IsBusy = false; Progress = 0; OnChanged(); }
    }

    [RelayCommand(CanExecute = nameof(HasPending))]
    private void Discard()
    {
        foreach (var s in Switches) s.Discard();
        OnChanged();
    }
}

public sealed partial class FeatureViewModel : ObservableObject
{
    private readonly FeaturesViewModel _owner;

    internal FeatureViewModel(OptionalFeature model, FeaturesViewModel owner)
    {
        Model = model;
        _owner = owner;
        IsEnabled = model.Enabled;
    }

    public OptionalFeature Model { get; private set; }
    public string Name => Model.Name;
    public string Description => Model.Description;
    /// <summary>False when whether it is on couldn't be read on this PC: the switch can't be changed.</summary>
    public bool CanChange => Model.Known;
    /// <summary>The short note shown for a feature that couldn't be read; null when it was read.</summary>
    public string? UnreadNote => Model.Known ? null : L.T("SettingUnread");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending))]
    public partial bool IsEnabled { get; set; }

    public bool IsPending => IsEnabled != Model.Enabled;

    partial void OnIsEnabledChanged(bool value)
    {
        if (!CanChange && value != Model.Enabled) { IsEnabled = Model.Enabled; return; } // gate: revert silently
        _owner.OnChanged();
    }

    internal void Commit() { Model = Model with { Enabled = IsEnabled }; OnPropertyChanged(nameof(IsPending)); }
    internal void Discard() => IsEnabled = Model.Enabled;
}

public sealed partial class FeaturesViewModel : ObservableObject
{
    private readonly IAppsService service;
    private readonly ISoundService sound;
    private readonly HelperNoticeViewModel? helper;
    private bool _rereadWanted, _rereading, _loading;

    public FeaturesViewModel(IAppsService service, ISoundService sound, HelperNoticeViewModel? helper = null)
    {
        this.service = service;
        this.sound = sound;
        this.helper = helper;
        // The notice lives as long as the app, and so does this page (the shell keeps its modules): no unsubscribe.
        if (helper is not null) helper.PropertyChanged += OnHelperChanged;
    }

    public ObservableCollection<FeatureViewModel> Features { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool RestartNeeded { get; set; }

    public int PendingCount => Features.Count(f => f.IsPending);
    public bool HasPending => PendingCount > 0;

    public async Task LoadAsync()
    {
        if (Features.Count > 0 || _loading) return;
        _loading = true;
        try
        {
            foreach (var f in await service.GetOptionalFeaturesAsync(CancellationToken.None)) Features.Add(new FeatureViewModel(f, this));
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
        finally { _loading = false; }
        OnChanged();
        // The helper came back while this first read ran: that read may predate it, so read the unread rows again.
        if (_rereadWanted) await RereadUnreadAsync();
    }

    private void OnHelperChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HelperNoticeViewModel.Issue)) _ = RereadUnreadAsync();
    }

    /// <summary>The helper came back while the app runs (its notice went to None, no restart needed): features whose
    /// state couldn't be read are read again, so they stop being locked. Only the unread rows are replaced; the rows that
    /// were read stay as they are, with the user's pending switches kept. While Apply runs, the re-read waits for it to
    /// finish. If the re-read fails, the list stays as it was.</summary>
    private async Task RereadUnreadAsync()
    {
        if (_rereading || helper?.Issue != HelperIssue.None) return;
        if (_loading) { _rereadWanted = true; return; } // the list is still empty; LoadAsync re-reads when it finishes
        if (!Features.Any(f => !f.Model.Known)) return;
        if (IsBusy) { _rereadWanted = true; return; }
        _rereadWanted = false;
        _rereading = true; // Apply waits for the re-read (not IsBusy: that shows the progress bar)
        OnChanged();
        try
        {
            var fresh = await service.GetOptionalFeaturesAsync(CancellationToken.None);
            var read = new Dictionary<string, FeatureViewModel>();
            foreach (var f in Features) if (f.Model.Known) read.TryAdd(f.Model.Id, f);
            var rows = fresh.Select(m => read.TryGetValue(m.Id, out var row) ? row : new FeatureViewModel(m, this)).ToList();
            Features.Clear();
            foreach (var row in rows) Features.Add(row);
        }
        catch (Exception) { /* keep the list as it was; a restart reads it again */ }
        finally { _rereading = false; OnChanged(); }
    }

    internal void OnChanged()
    {
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(HasPending));
        ApplyCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
    }

    private bool CanApply() => !IsBusy && !_rereading && HasPending;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var pending = Features.Where(f => f.IsPending).ToList();
        IsBusy = true;
        sound.Play(SoundEvent.Sweep);
        try
        {
            var r = await service.SetFeaturesAsync(pending.ToDictionary(f => f.Model.Id, f => f.IsEnabled), new UiProgress<double>(p => Progress = p), CancellationToken.None);
            foreach (var f in pending) f.Commit();
            RestartNeeded = r.RestartNeeded || pending.Any(f => f.Model.RequiresRestart);
            Message = UserMessages.Success(L.Plural("AppsFeaturesChanged", r.Succeeded) + (RestartNeeded ? L.T("RestartToFinish") : ""));
            sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { Message = HelperNoticeViewModel.Fail(helper, e, ModuleId.Applications); sound.Play(SoundEvent.Error); }
        finally
        {
            IsBusy = false; Progress = 0; OnChanged();
            if (_rereadWanted) _ = RereadUnreadAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(HasPending))]
    private void Discard()
    {
        foreach (var f in Features) f.Discard();
        OnChanged();
    }
}
