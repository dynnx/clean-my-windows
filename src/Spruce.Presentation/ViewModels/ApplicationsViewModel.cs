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
        Install = new InstallViewModel(apps, context.Sound);
        Features = new FeaturesViewModel(apps, context.Sound, context.Helper);
    }

    public override IReadOnlyList<TabItem> Tabs { get; } =
    [
        new("", L.T("TabOverview")), new("uninstaller", L.T("AppsTabUninstaller")), new("updater", L.T("AppsTabUpdater")),
        new("builtin", L.T("AppsTabBuiltIn")), new("install", L.T("AppsTabInstall")), new("features", L.T("AppsTabFeatures")),
    ];

    public UninstallerViewModel Uninstaller { get; }
    public UpdaterViewModel Updater { get; }
    public BuiltInAppsViewModel BuiltIn { get; }
    public InstallViewModel Install { get; }
    public FeaturesViewModel Features { get; }

    protected override Task OnTabSelectedAsync(string tab) => tab switch
    {
        "uninstaller" => Uninstaller.LoadAsync(),
        "updater" => Updater.LoadAsync(),
        "builtin" => BuiltIn.LoadAsync(),
        "install" => Install.LoadAsync(),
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

public sealed record CatalogCategory(string Name, IReadOnlyList<Selectable<CatalogApp>> Apps);

public sealed partial class InstallViewModel(IAppsService service, ISoundService sound) : ObservableObject
{
    private List<Selectable<CatalogApp>> _all = [];

    public ObservableCollection<CatalogCategory> Categories { get; } = [];
    public ObservableCollection<CatalogPreset> Presets { get; } = [];

    [ObservableProperty] public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallSelectedCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial string? Message { get; set; }

    public int SelectedCount => _all.Count(a => a.IsSelected);

    partial void OnSearchTextChanged(string value) => Rebuild();

    public async Task LoadAsync()
    {
        if (_all.Count > 0) return;
        try
        {
            _all = (await service.GetCatalogAsync(CancellationToken.None)).Select(a => new Selectable<CatalogApp>(a)).ToList();
            foreach (var row in _all)
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(row.IsSelected)) { OnPropertyChanged(nameof(SelectedCount)); InstallSelectedCommand.NotifyCanExecuteChanged(); } };
            Presets.Clear();
            foreach (var p in await service.GetCatalogPresetsAsync(CancellationToken.None)) Presets.Add(p);
            Rebuild();
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
    }

    private void Rebuild()
    {
        var s = SearchText.Trim();
        Categories.Clear();
        foreach (var g in _all.Where(a => s.Length == 0 || a.Model.Name.Contains(s, StringComparison.OrdinalIgnoreCase) || a.Model.Description.Contains(s, StringComparison.OrdinalIgnoreCase))
                              .GroupBy(a => a.Model.Category))
            Categories.Add(new CatalogCategory(g.Key, g.OrderBy(a => a.Model.Name, StringComparer.OrdinalIgnoreCase).ToList()));
    }

    /// <summary>Ticks every not-yet-installed app of a preset (Lite / Developer / Gaming).</summary>
    [RelayCommand]
    private void ApplyPreset(CatalogPreset? preset)
    {
        if (preset is null) return;
        var ids = preset.AppIds.ToHashSet();
        foreach (var a in _all) if (ids.Contains(a.Model.Id) && !a.Model.Installed) a.IsSelected = true;
        sound.Play(SoundEvent.Select);
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var a in _all) a.IsSelected = false;
    }

    private bool CanInstall() => !IsBusy && SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallSelectedAsync()
    {
        var picked = _all.Where(a => a.IsSelected).ToList();
        IsBusy = true;
        sound.Play(SoundEvent.Sweep);
        foreach (var p in picked) p.Status = L.T("StatusWaiting");
        try
        {
            var r = await service.InstallAsync(picked.Select(a => a.Model.Id).ToList(), new UiProgress<RunProgress>(p =>
            {
                var row = picked.FirstOrDefault(a => a.Model.Id == p.CardKey);
                if (row is null) return;
                row.Progress = p.Fraction;
                row.Status = p.Fraction >= 1 ? L.T("StatusInstalled") : L.T("StatusInstalling");
            }), CancellationToken.None);
            foreach (var a in picked) { a.Model = a.Model with { Installed = true }; a.IsSelected = false; a.Status = L.T("StatusInstalled"); }
            Message = UserMessages.Success(L.Plural("AppsInstalled", r.Succeeded));
            sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { Message = UserMessages.Error(e); sound.Play(SoundEvent.Error); }
        finally { IsBusy = false; OnPropertyChanged(nameof(SelectedCount)); }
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
