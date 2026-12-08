using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.Presentation.ViewModels;

/// <summary>Where one app of an install run is. Everything from <see cref="Installed"/> on is final.</summary>
public enum InstallPhase { Queued, Downloading, Installing, Installed, InstalledRestart, AlreadyInstalled, Failed, Cancelled }

/// <summary>
/// The per-app status of <see cref="Services.IAppsService.InstallAsync"/>, carried in the ordinary
/// <see cref="RunProgress"/> (CardKey = the catalog id) so the contract stays as it was: Fraction is that app's own
/// progress 0..1 (any caller can show it), Ticker holds the phase, the download percentage when winget printed one,
/// and the failure reason. Implementations report with <see cref="Report"/>; the App Installer page reads with
/// <see cref="TryRead"/>.
/// </summary>
public static class InstallProgress
{
    private const string Prefix = "install|";

    /// <summary>The app's own progress for a phase: download 5–80 %, then installing, then done.</summary>
    public static double FractionFor(InstallPhase phase, int? downloadPercent) => phase switch
    {
        InstallPhase.Queued => 0,
        InstallPhase.Downloading => 0.05 + 0.75 * Math.Clamp((downloadPercent ?? 0) / 100.0, 0, 1),
        InstallPhase.Installing => 0.85,
        _ => 1,
    };

    public static RunProgress Report(string catalogId, InstallPhase phase, int? downloadPercent = null, string? reason = null)
    {
        int? pct = downloadPercent is { } d ? Math.Clamp(d, 0, 100) : null;
        return new RunProgress(catalogId, FractionFor(phase, pct),
            Prefix + phase.ToString() + "|" + (pct?.ToString(CultureInfo.InvariantCulture) ?? "") + "|" + reason);
    }

    public static bool TryRead(RunProgress p, out InstallPhase phase, out int? downloadPercent, out string? reason)
    {
        phase = InstallPhase.Queued;
        downloadPercent = null;
        reason = null;
        if (p.Ticker is not { } t || !t.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var parts = t[Prefix.Length..].Split('|', 3);
        if (parts.Length < 3 || !Enum.TryParse(parts[0], out phase) || !Enum.IsDefined(phase)) return false;
        if (int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pct)) downloadPercent = pct;
        reason = parts[2].Length > 0 ? parts[2] : null;
        return true;
    }

    public static bool IsFinal(InstallPhase phase) => phase >= InstallPhase.Installed;
    public static bool Succeeded(InstallPhase phase) => phase is InstallPhase.Installed or InstallPhase.InstalledRestart;
}

/// <summary>One app card on the App Installer page.</summary>
public sealed partial class InstallerAppViewModel : ObservableObject
{
    private readonly InstallerViewModel _owner;
    private bool _isSelected;

    internal InstallerAppViewModel(CatalogApp model, int categoryIndex, InstallerViewModel owner)
    {
        Model = model;
        CategoryIndex = categoryIndex;
        _owner = owner;
        Monogram = MakeMonogram(model.Name);
        IsInstalled = model.Installed;
    }

    public CatalogApp Model { get; }
    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Description => Model.Description;
    public string Category => Model.Category;
    public string WingetId => Model.WingetId;
    /// <summary>The category's place in the catalog (the page picks the badge colour by it).</summary>
    public int CategoryIndex { get; }
    /// <summary>One to three characters for the badge (our own monogram; no third-party logos).</summary>
    public string Monogram { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    public partial bool IsInstalled { get; set; }

    /// <summary>An app that is already installed can't be ticked.</summary>
    public bool CanSelect => !IsInstalled;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value && !CanSelect) value = false;
            if (SetProperty(ref _isSelected, value)) _owner.OnSelectionChanged();
        }
    }

    /// <summary>Null when the app isn't part of an install run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(IsActive), nameof(IsFailed), nameof(IsDone))]
    public partial InstallPhase? Phase { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial int? DownloadPercent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial string? FailureReason { get; set; }

    /// <summary>This app's own progress, 0..1.</summary>
    [ObservableProperty] public partial double Progress { get; set; }

    public bool IsActive => Phase is InstallPhase.Downloading or InstallPhase.Installing;
    public bool IsFailed => Phase == InstallPhase.Failed;
    public bool IsDone => Phase is { } p && InstallProgress.IsFinal(p);

    public string? StatusText => Phase switch
    {
        InstallPhase.Queued => L.T("InstallerStatusQueued"),
        InstallPhase.Downloading => DownloadPercent is { } d ? L.T("InstallerStatusDownloadingPct", d) : L.T("InstallerStatusDownloading"),
        InstallPhase.Installing => L.T("InstallerStatusInstalling"),
        InstallPhase.Installed => L.T("InstallerStatusInstalled"),
        InstallPhase.InstalledRestart => L.T("InstallerStatusInstalledRestart"),
        InstallPhase.AlreadyInstalled => L.T("InstallerStatusSkipped"),
        InstallPhase.Failed => L.T("InstallerStatusFailed", FailureReason ?? L.T("InstallerReasonUnknown")),
        InstallPhase.Cancelled => L.T("InstallerStatusCancelled"),
        _ => null,
    };

    internal void ResetRun()
    {
        Phase = null;
        DownloadPercent = null;
        FailureReason = null;
        Progress = 0;
    }

    /// <summary>"VLC", "GC" (Google Chrome), "PT" (PowerToys), "7Z": a short all-caps word as it is, else the first
    /// letters of the first two words, else the first letter plus the next capital of a one-word name.</summary>
    public static string MakeMonogram(string name)
    {
        var words = name.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => w.Length > 0)
            .ToList();
        if (words.Count == 0) return "?";
        var first = words[0];
        if (first.Length is >= 2 and <= 3 && first.All(c => char.IsUpper(c) || char.IsDigit(c))) return first;
        if (words.Count >= 2) return string.Concat(char.ToUpperInvariant(first[0]), char.ToUpperInvariant(words[1][0]));
        var next = first.Skip(1).FirstOrDefault(char.IsUpper);
        return next == default ? char.ToUpperInvariant(first[0]).ToString() : string.Concat(char.ToUpperInvariant(first[0]), next);
    }
}

/// <summary>A category section of the grid (only the apps that pass the search and the category filter).</summary>
public sealed record InstallerCategory(string Name, int ColorIndex, IReadOnlyList<InstallerAppViewModel> Apps);

/// <summary>A category chip. Name null = every category.</summary>
public sealed record InstallerCategoryChip(string? Name, string Label, int ColorIndex);

public enum InstallerState { Browse, Installing, Finished }

/// <summary>
/// App Installer (a module without the scan flow, like Space Lens): the searchable, categorised grid of winget apps,
/// click to select, presets, then "Install Selected (n)" installs them one after another with winget, silently, as the
/// signed-in user (installers that install for every user ask for administrator permission themselves). Each app shows
/// its real status (queued, downloading n %, installing, installed, already installed, failed and why, cancelled);
/// Cancel stops a download at once and the queue after the app that is installing (an installer is never killed
/// half-way). The run is recorded in the history; installing can't be undone here (the Uninstaller removes apps).
/// </summary>
public sealed partial class InstallerViewModel : ModuleViewModelBase
{
    private List<InstallerAppViewModel> _all = [];
    private CancellationTokenSource? _cts;
    private Task? _loading;

    public InstallerViewModel(ModuleContext context) : base(ModuleId.Installer, context, withFlow: false)
    {
        Queue.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ProgressText));
    }

    /// <summary>The visible sections, in catalog order.</summary>
    public ObservableCollection<InstallerCategory> Categories { get; } = [];
    public ObservableCollection<InstallerCategoryChip> Chips { get; } = [];
    public ObservableCollection<CatalogPreset> Presets { get; } = [];
    /// <summary>The apps of the current (or last) install run, in install order.</summary>
    public ObservableCollection<InstallerAppViewModel> Queue { get; } = [];
    /// <summary>Every app of the catalog.</summary>
    public IReadOnlyList<InstallerAppViewModel> Apps => _all;

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    /// <summary>The category shown; null = all.</summary>
    [ObservableProperty] public partial string? CategoryFilter { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInstalling), nameof(IsFinished), nameof(IsBrowsing))]
    [NotifyCanExecuteChangedFor(nameof(InstallSelectedCommand), nameof(CancelCommand), nameof(FinishCommand), nameof(ApplyPresetCommand), nameof(ClearSelectionCommand))]
    public partial InstallerState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoMatches))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty] public partial double OverallProgress { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    public partial bool IsCancelling { get; set; }

    [ObservableProperty] public partial string? Message { get; set; }
    /// <summary>The finished run in one line ("3 installed · 1 failed").</summary>
    [ObservableProperty] public partial string? ResultText { get; set; }
    [ObservableProperty] public partial bool RestartNeeded { get; set; }
    /// <summary>The history entry of the last run (null when nothing was installed).</summary>
    [ObservableProperty] public partial string? HistoryEntryId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    public partial InstallerAppViewModel? CurrentApp { get; set; }

    public bool IsBrowsing => State == InstallerState.Browse;
    public bool IsInstalling => State == InstallerState.Installing;
    public bool IsFinished => State == InstallerState.Finished;

    public int SelectedCount => _all.Count(a => a.IsSelected);
    public bool HasSelection => SelectedCount > 0;
    public string InstallButtonText => L.T("InstallerInstallSelected", SelectedCount);
    public string SelectionSummary => SelectedCount == 0 ? L.T("InstallerNothingSelected") : L.Plural("InstallerSelected", SelectedCount);
    public bool NoMatches => !IsLoading && _all.Count > 0 && Categories.Count == 0;

    /// <summary>"Installing 2 of 5 · Firefox: Downloading 42%" while a run is going.</summary>
    public string ProgressText
    {
        get
        {
            if (Queue.Count == 0) return "";
            if (IsCancelling) return L.T("InstallerCancelling");
            int done = Queue.Count(a => a.IsDone);
            var head = L.T("InstallerProgress", Math.Min(done + 1, Queue.Count), Queue.Count);
            return CurrentApp is { StatusText: { } s } c ? head + L.T("ListSeparator") + c.Name + ": " + s : head;
        }
    }

    partial void OnSearchTextChanged(string value) => Rebuild();
    partial void OnCategoryFilterChanged(string? value) => Rebuild();

    protected override Task OnFirstActivateAsync() => LoadAsync();

    /// <summary>Reads the catalog (and which apps are installed) once.</summary>
    public Task LoadAsync() => _loading ??= LoadCoreAsync();

    private async Task LoadCoreAsync()
    {
        IsLoading = true;
        try
        {
            var apps = await Context.Services.Apps.GetCatalogAsync(CancellationToken.None);
            var order = apps.Select(a => a.Category).Distinct().ToList();
            _all = apps.Select(a => new InstallerAppViewModel(a, order.IndexOf(a.Category), this)).ToList();
            Chips.Clear();
            Chips.Add(new InstallerCategoryChip(null, L.T("InstallerAll"), -1));
            for (int i = 0; i < order.Count; i++) Chips.Add(new InstallerCategoryChip(order[i], order[i], i));
            Presets.Clear();
            foreach (var p in await Context.Services.Apps.GetCatalogPresetsAsync(CancellationToken.None)) Presets.Add(p);
            OnPropertyChanged(nameof(Apps));
        }
        catch (Exception e) { Message = UserMessages.Error(e); _loading = null; }
        finally
        {
            IsLoading = false;
            Rebuild();
            OnSelectionChanged();
        }
    }

    private Task? _refreshing;

    /// <summary>
    /// Reads again which catalog apps are installed (the page calls it each time it is shown): an app removed in the
    /// Uninstaller since becomes selectable, one installed elsewhere gets its Installed badge (and loses its tick).
    /// Only on the grid after the first load; a failed read keeps what is shown.
    /// </summary>
    public Task RefreshInstalledAsync()
    {
        if (_loading is not { IsCompleted: true } || !IsBrowsing || _refreshing is { IsCompleted: false }) return Task.CompletedTask;
        return _refreshing = RefreshCoreAsync();
    }

    private async Task RefreshCoreAsync()
    {
        IReadOnlyList<CatalogApp> apps;
        try { apps = await Context.Services.Apps.GetCatalogAsync(CancellationToken.None); }
        catch (Exception) { return; } // not worth a message: the grid stays as it was
        if (!IsBrowsing) return; // an install started meanwhile; it sets the states itself
        var installed = apps.ToDictionary(a => a.Id, a => a.Installed, StringComparer.Ordinal);
        foreach (var a in _all)
        {
            if (!installed.TryGetValue(a.Id, out var now) || a.IsInstalled == now) continue;
            if (now) a.IsSelected = false;
            a.IsInstalled = now;
        }
        OnSelectionChanged();
    }

    private void Rebuild()
    {
        var s = SearchText.Trim();
        Categories.Clear();
        foreach (var g in _all.Where(a => (CategoryFilter is null || a.Category == CategoryFilter) && Matches(a, s)).GroupBy(a => a.CategoryIndex).OrderBy(g => g.Key))
            Categories.Add(new InstallerCategory(g.First().Category, g.Key, g.ToList()));
        OnPropertyChanged(nameof(NoMatches));
    }

    private static bool Matches(InstallerAppViewModel a, string s) => s.Length == 0
        || a.Name.Contains(s, StringComparison.CurrentCultureIgnoreCase)
        || a.Description.Contains(s, StringComparison.CurrentCultureIgnoreCase)
        || a.Category.Contains(s, StringComparison.CurrentCultureIgnoreCase)
        || a.WingetId.Contains(s, StringComparison.OrdinalIgnoreCase);

    internal void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(InstallButtonText));
        OnPropertyChanged(nameof(SelectionSummary));
        InstallSelectedCommand.NotifyCanExecuteChanged();
        ClearSelectionCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Ticks or unticks one app by its catalog id (the cards and the screenshot tour). Installed apps and
    /// anything during an install run are left as they are.</summary>
    public void Toggle(string catalogId)
    {
        if (!IsBrowsing) return;
        var app = _all.FirstOrDefault(a => a.Id == catalogId);
        if (app is null || !app.CanSelect) return;
        app.IsSelected = !app.IsSelected;
        Sound.Play(SoundEvent.Select);
    }

    [RelayCommand]
    private void ToggleApp(InstallerAppViewModel? app)
    {
        if (app is not null) Toggle(app.Id);
    }

    [RelayCommand]
    private void SelectCategory(string? name) => CategoryFilter = name;

    /// <summary>Ticks every app of a preset that isn't installed yet (adds to what is ticked).</summary>
    [RelayCommand(CanExecute = nameof(IsBrowsing))]
    private void ApplyPreset(CatalogPreset? preset)
    {
        if (preset is null || !IsBrowsing) return;
        var ids = preset.AppIds.ToHashSet(StringComparer.Ordinal);
        foreach (var a in _all) if (ids.Contains(a.Id) && a.CanSelect) a.IsSelected = true;
        Sound.Play(SoundEvent.Select);
    }

    private bool CanClear() => IsBrowsing && HasSelection;

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void ClearSelection()
    {
        foreach (var a in _all) a.IsSelected = false;
    }

    private bool CanInstall() => IsBrowsing && HasSelection;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallSelectedAsync()
    {
        var picked = _all.Where(a => a.IsSelected && a.CanSelect).ToList();
        if (picked.Count == 0) return;
        Queue.Clear();
        foreach (var a in picked)
        {
            a.ResetRun();
            a.Phase = InstallPhase.Queued;
            Queue.Add(a);
        }
        Message = null;
        ResultText = null;
        RestartNeeded = false;
        HistoryEntryId = null;
        OverallProgress = 0;
        IsCancelling = false;
        CurrentApp = null;
        State = InstallerState.Installing;
        Sound.Play(SoundEvent.Sweep);

        var cts = _cts = new CancellationTokenSource();
        Exception? error = null;
        try
        {
            var r = await Context.Services.Apps.InstallAsync(picked.Select(a => a.Id).ToList(), new UiProgress<RunProgress>(OnProgress), cts.Token);
            HistoryEntryId = r.HistoryEntryId;
            RestartNeeded = r.RestartNeeded;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception e) { error = e; }
        finally
        {
            _cts = null;
            cts.Dispose();
        }

        // Nothing ran at all (winget missing, say): back to the grid with the ticks kept and the reason shown.
        if (error is not null && !Queue.Any(a => a.IsDone))
        {
            foreach (var a in Queue) a.ResetRun();
            Queue.Clear();
            CurrentApp = null;
            IsCancelling = false;
            State = InstallerState.Browse;
            Message = UserMessages.Error(error);
            Sound.Play(SoundEvent.Error);
            return;
        }
        var why = error is null ? null : UserMessages.Error(error);
        foreach (var a in Queue.Where(a => !a.IsDone))
        {
            a.FailureReason = why;
            a.Phase = cts.IsCancellationRequested ? InstallPhase.Cancelled : InstallPhase.Failed;
            a.Progress = 1;
        }
        Complete(picked);
    }

    private void Complete(List<InstallerAppViewModel> picked)
    {
        foreach (var a in picked)
        {
            if (a.Phase is { } p && (InstallProgress.Succeeded(p) || p == InstallPhase.AlreadyInstalled))
            {
                a.IsSelected = false;
                a.IsInstalled = true;
            }
        }
        int ok = picked.Count(a => a.Phase is { } p && InstallProgress.Succeeded(p));
        int skipped = picked.Count(a => a.Phase == InstallPhase.AlreadyInstalled);
        int failed = picked.Count(a => a.Phase == InstallPhase.Failed);
        int cancelled = picked.Count(a => a.Phase == InstallPhase.Cancelled);
        RestartNeeded |= picked.Any(a => a.Phase == InstallPhase.InstalledRestart);
        var parts = new List<string>();
        if (ok > 0) parts.Add(L.Plural("InstallerResultInstalled", ok));
        if (skipped > 0) parts.Add(L.Plural("InstallerResultSkipped", skipped));
        if (failed > 0) parts.Add(L.Plural("InstallerResultFailed", failed));
        if (cancelled > 0) parts.Add(L.Plural("InstallerResultCancelled", cancelled));
        ResultText = string.Join(L.T("ListSeparator"), parts) + (RestartNeeded ? L.T("RestartToFinish") : "");
        Message = failed > 0 ? UserMessages.Failure(ResultText) : UserMessages.Success(ResultText);
        Sound.Play(failed > 0 ? SoundEvent.Error : SoundEvent.Done);
        OverallProgress = 1;
        CurrentApp = null;
        IsCancelling = false;
        State = InstallerState.Finished;
        OnSelectionChanged();
    }

    private void OnProgress(RunProgress p)
    {
        var app = Queue.FirstOrDefault(a => a.Id == p.CardKey);
        if (app is null) return;
        if (InstallProgress.TryRead(p, out var phase, out var pct, out var reason))
        {
            app.Phase = phase;
            app.DownloadPercent = phase == InstallPhase.Downloading ? pct : null;
            app.FailureReason = phase == InstallPhase.Failed ? reason : null;
        }
        else
        {
            // A service that only reports fractions.
            app.Phase = p.Fraction >= 1 ? InstallPhase.Installed : InstallPhase.Installing;
        }
        app.Progress = Math.Clamp(p.Fraction, 0, 1);
        if (app.IsActive) CurrentApp = app;
        else if (CurrentApp == app && app.IsDone) CurrentApp = null;
        OverallProgress = Queue.Count == 0 ? 0 : Queue.Average(a => a.Progress);
        OnPropertyChanged(nameof(ProgressText));
    }

    private bool CanCancel() => IsInstalling && !IsCancelling;

    /// <summary>Stops the run: a download stops at once, an app that is installing finishes, the rest are skipped.</summary>
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        if (_cts is null) return;
        IsCancelling = true;
        _cts.Cancel();
        Sound.Play(SoundEvent.Tock);
    }

    /// <summary>Back to the grid after a run (the statuses are cleared; failed apps stay ticked for another try).</summary>
    [RelayCommand(CanExecute = nameof(IsFinished))]
    private void Finish()
    {
        foreach (var a in Queue) a.ResetRun();
        Queue.Clear();
        ResultText = null;
        OverallProgress = 0;
        State = InstallerState.Browse;
        OnSelectionChanged();
    }
}
