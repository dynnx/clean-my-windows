using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

public sealed partial class TweakItemViewModel : ObservableObject
{
    private readonly TweaksViewModel _owner;
    private bool _suppress;

    internal TweakItemViewModel(TweakInfo model, TweaksViewModel owner)
    {
        Model = model;
        _owner = owner;
        _suppress = true;
        IsOn = model.IsOn;
        _suppress = false;
    }

    /// <summary>The state Windows is in now (what was read on open, or after the last apply).</summary>
    public TweakInfo Model { get; private set; }
    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Description => Model.Description;
    public string Group => Model.Group;
    public Risk Risk => Model.Risk;
    public bool IsExpert => Model.Risk == Risk.Expert;
    public bool IsModerate => Model.Risk == Risk.Moderate;
    /// <summary>One-line red warning for Expert items.</summary>
    public string? Warning => Model.Warning;
    public bool RequiresRestart => Model.RequiresRestart;
    /// <summary>The state a scan suggests (null = no suggestion; never for a setting that couldn't be read).</summary>
    public bool? Recommended => IsKnown ? Model.Recommended : null;
    public bool HasRecommendation => Recommended is not null;
    /// <summary>False when this setting's state couldn't be read on this PC: the switch shows nothing real, so it can't
    /// be changed, suggested or saved.</summary>
    public bool IsKnown => Model.Known;
    /// <summary>The short note shown under a setting that couldn't be read; null when it was read.</summary>
    public string? UnreadNote => IsKnown ? null : L.T("SettingUnread");
    /// <summary>The group's line icon (TweakGroups).</summary>
    public string IconKey => TweakGroups.StyleFor(Model.Group).IconKey;

    /// <summary>The switch. Differs from Model.IsOn while the change is pending.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending))]
    public partial bool IsOn { get; set; }

    public bool IsPending => IsOn != Model.IsOn;

    /// <summary>Expert items can be changed only in Expert mode; a setting that couldn't be read never can.</summary>
    public bool CanChange => IsKnown && (!IsExpert || _owner.ExpertMode);

    partial void OnIsOnChanged(bool value)
    {
        if (_suppress) return;
        if (!CanChange)
        {
            Set(!value); // gate: revert silently
            return;
        }
        _owner.OnItemChanged(this);
    }

    internal void Set(bool value)
    {
        _suppress = true;
        IsOn = value;
        _suppress = false;
    }

    internal void Commit() { Model = Model with { IsOn = IsOn }; OnPropertyChanged(nameof(IsPending)); }
    internal void Discard() => Set(Model.IsOn);
    internal void NotifyGate() => OnPropertyChanged(nameof(CanChange));
}


public sealed record TweakGroupViewModel(string Name, IReadOnlyList<TweakItemViewModel> Items);

/// <summary>The review's segmented filter: what the scan suggests, every setting, or only the pending changes.</summary>
public enum TweakFilter { Recommended, All, Changed }

/// <summary>A row in the review's category list: icon tile, name, subtitle and "n of m" (changes of settings).</summary>
public sealed partial class TweakCategoryViewModel : ObservableObject
{
    internal TweakCategoryViewModel(string name)
    {
        Name = name;
        Style = TweakGroups.StyleFor(name);
    }

    public string Name { get; }
    public TweakGroupStyle Style { get; }
    public string IconKey => Style.IconKey;
    public string Hue => Style.Hue;
    public string Subtitle => Style.Subtitle;

    /// <summary>Settings in this group under the current filter.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText))]
    public partial int Total { get; set; }

    /// <summary>Pending changes in this group.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText))]
    public partial int Pending { get; set; }

    public string CountText => L.T("CountOfTotal", Pending, Total);
}

/// <summary>
/// Tweaks follows the standard module flow (DESIGN.md §1): landing → a scan that reads every setting's real state →
/// results ("7 recommended changes", one card per area) → a two-column review (categories, switches) → apply →
/// done. The scan stages the suggested changes as pending, as other modules pre-select their safe items; nothing
/// changes until Apply. Expert items stay hidden until Expert mode is on (which itself needs a confirmation), and
/// applying any Expert change needs a second confirmation.
/// </summary>
public sealed partial class TweaksViewModel : ModuleViewModelBase
{
    private List<TweakItemViewModel> _all = [];

    public TweaksViewModel(ModuleContext context) : base(ModuleId.Tweaks, context, withFlow: false)
    {
        context.Preferences.PropertyChanged += OnPreferencesChanged;
        UseFlow(new TweakScan(this)).PropertyChanged += OnFlowChanged;
    }

    public ObservableCollection<TweakGroupViewModel> Groups { get; } = [];
    public ObservableCollection<TweakItemViewModel> PendingChanges { get; } = [];
    /// <summary>Group names in catalogue order (all groups, before search and filter).</summary>
    public ObservableCollection<string> GroupNames { get; } = [];
    /// <summary>The review's left column: groups that have settings under the current filter, in area order.</summary>
    public ObservableCollection<TweakCategoryViewModel> Categories { get; } = [];

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    /// <summary>The group shown on the right; null = every group.</summary>
    [ObservableProperty] public partial string? SelectedGroup { get; set; }
    [ObservableProperty] public partial TweakFilter Filter { get; set; } = TweakFilter.All;
    [ObservableProperty] public partial bool IsLoading { get; set; }
    /// <summary>The review pane is over the results.</summary>
    [ObservableProperty] public partial bool IsReviewOpen { get; set; }
    /// <summary>Changes the last scan suggested (staged as pending).</summary>
    [ObservableProperty] public partial int RecommendedChangeCount { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(ConfirmApplyCommand), nameof(DiscardCommand))]
    public partial bool IsApplying { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool RestartNeeded { get; set; }
    /// <summary>"Turn on Expert mode?" sheet.</summary>
    [ObservableProperty] public partial bool IsExpertConfirmOpen { get; set; }
    /// <summary>Second confirmation before applying Expert changes.</summary>
    [ObservableProperty] public partial bool IsApplyConfirmOpen { get; set; }

    public bool ExpertMode => Context.Preferences.ExpertMode;
    public int PendingCount => PendingChanges.Count;
    public bool HasPending => PendingChanges.Count > 0;
    public bool PendingHasExpert => PendingChanges.Any(p => p.IsExpert);
    public string PendingText => PendingCount == 0 ? L.T("TweaksNoChanges") : L.Plural("TweaksChangesToApply", PendingCount);
    /// <summary>The review's action button: "Apply 3".</summary>
    public string ApplyLabel => Context.Helper?.BlocksActions == true ? Context.Helper.ActionLabel
        : PendingCount == 0 ? L.T("TweaksApply") : L.T("TweaksApplyCount", PendingCount);
    public int HiddenExpertCount => ExpertMode ? 0 : _all.Count(t => t.IsExpert);
    public IReadOnlyList<TweakItemViewModel> AllTweaks => _all;
    /// <summary>Settings the review can show (Expert ones only in Expert mode).</summary>
    public int VisibleCount => _all.Count(Visible);

    /// <summary>Title over the review's switch list: the group, "Results" while searching, or "All settings".</summary>
    public string ListTitle => SearchText.Trim().Length > 0 ? L.T("TweaksResults") : SelectedGroup ?? L.T("TweaksAllSettings");

    /// <summary>One line under it: how many settings, and how many of them change.</summary>
    public string ListNote
    {
        get
        {
            var shown = Groups.SelectMany(g => g.Items).ToList();
            var s = SearchText.Trim();
            if (s.Length > 0) return L.Plural("TweaksSearchMatch", shown.Count, s);
            int pending = shown.Count(t => t.IsPending);
            return pending > 0 ? L.Plural("TweaksSettingsToChange", shown.Count, Format.Num(pending)) : L.Plural("TweaksSettings", shown.Count);
        }
    }

    partial void OnSearchTextChanged(string value) => Rebuild();
    partial void OnSelectedGroupChanged(string? value) => Rebuild();

    partial void OnFilterChanged(TweakFilter value)
    {
        RebuildCategories();
        Rebuild();
    }

    /// <summary>Reads every tweak's real current state (no suggestions staged).</summary>
    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Load(await Context.Services.Tweaks.GetTweaksAsync(CancellationToken.None));
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
        finally { IsLoading = false; NotifyPending(); }
    }

    private void Load(IReadOnlyList<TweakInfo> list)
    {
        _all = list.Select(t => new TweakItemViewModel(t, this)).ToList();
        PendingChanges.Clear();
        GroupNames.Clear();
        foreach (var g in _all.Select(t => t.Group).Distinct()) GroupNames.Add(g);
        if (SelectedGroup is { } sel && !GroupNames.Contains(sel)) SelectedGroup = null;
        RebuildCategories();
        Rebuild();
        OnPropertyChanged(nameof(HiddenExpertCount));
        OnPropertyChanged(nameof(VisibleCount));
    }

    internal void OnItemChanged(TweakItemViewModel item)
    {
        if (item.IsPending) { if (!PendingChanges.Contains(item)) PendingChanges.Add(item); }
        else PendingChanges.Remove(item);
        Sound.Play(SoundEvent.Toggle);
        NotifyPending();
    }

    // ---------- scan (the flow's IScanService) ----------

    private async Task<ModuleScanResult> ScanAsync(IProgress<ScanProgress> progress, CancellationToken ct)
    {
        IsLoading = true;
        try
        {
            var relay = new Relay<ScanProgress>(progress.Report);
            var detect = Context.Services.Tweaks.DetectAsync(relay, ct);
            // A service that can't say what it is checking still gets a ring that moves while Windows answers.
            var t0 = Environment.TickCount64;
            while (!detect.IsCompleted)
            {
                await Task.WhenAny(detect, Task.Delay(90, CancellationToken.None));
                if (!detect.IsCompleted && !relay.Used)
                    progress.Report(new ScanProgress(0.92 * (1 - Math.Exp(-(Environment.TickCount64 - t0) / 1600.0)), L.T("TweaksReading")));
            }
            var list = await detect;
            ct.ThrowIfCancellationRequested();
            Load(list);
            StageRecommendations();
            return BuildResult();
        }
        finally
        {
            IsLoading = false;
            NotifyPending();
        }
    }

    /// <summary>Suggested states that differ from Windows become pending changes (Expert items never are).</summary>
    private void StageRecommendations()
    {
        int n = 0;
        foreach (var t in _all)
        {
            if (t.Recommended is not bool r || r == t.IsOn || t.IsExpert || !t.CanChange) continue;
            t.Set(r);
            PendingChanges.Add(t);
            n++;
        }
        RecommendedChangeCount = n;
        Rebuild();
    }

    private ModuleScanResult BuildResult()
    {
        var visible = _all.Where(Visible).ToList();
        var cards = new List<ResultCard>();
        foreach (var area in TweakGroups.Areas)
        {
            var inArea = visible.Count(t => AreaKey(t) == area.Key);
            if (inArea == 0) continue;
            cards.Add(new ResultCard(area.Key, area.Label, PendingIn(area.Key), L.T("TweaksCardUnit"), null, L.Plural("TweaksCardSub", inArea)));
        }
        int n = RecommendedChangeCount;
        var title = n > 0 ? L.Plural("TweaksRecommended", n) : L.T("TweaksSetUpWell");
        var sub = n > 0
            ? L.Plural("TweaksRecommendedSub", visible.Count)
            : L.Plural("TweaksSetUpWellSub", visible.Count);
        return new ModuleScanResult(ModuleId.Tweaks, title, sub, cards, []);
    }

    private static string AreaKey(TweakItemViewModel t) => TweakGroups.AreaFor(t.Group).Key;
    private int PendingIn(string areaKey) => PendingChanges.Count(p => AreaKey(p) == areaKey);

    // ---------- run (the flow's apply) ----------

    private async Task<RunSummary> RunAsync(IProgress<RunProgress> progress, CancellationToken ct)
    {
        var pending = PendingChanges.OrderBy(t => TweakGroups.AreaIndex(t.Group)).ToList();
        if (pending.Count == 0) return new RunSummary(L.T("TweaksNothingChanged"), [new DoneStat(Format.Num(0), L.Plural("TweaksStatChanged", 0))]);
        // Each card counts down while its area's changes are applied, in card order.
        var ranges = new List<(string Key, int Start, int Count)>();
        foreach (var g in pending.Select((t, i) => (Key: AreaKey(t), Index: i)).GroupBy(x => x.Key))
            ranges.Add((g.Key, g.First().Index, g.Count()));
        var apply = new UiProgress<double>(f =>
        {
            Progress = f;
            double done = Math.Clamp(f, 0, 1) * pending.Count;
            var current = pending[Math.Clamp((int)done, 0, pending.Count - 1)];
            var ticker = current.IsOn ? L.T("TweaksTurningOn", current.Name) : L.T("TweaksTurningOff", current.Name);
            foreach (var (key, start, count) in ranges)
                progress.Report(new RunProgress(key, Math.Clamp((done - start) / count, 0, 1), ticker));
        });
        var result = await ApplyCoreAsync(pending, apply, ct);
        var outside = result.SetOutside ?? [];
        var otherFailed = result.Failed - outside.Count;
        var sub = result.Failed > 0
            ? L.Plural("TweaksChanged", result.Applied)
              + (otherFailed > 0 ? L.Plural("TweaksNotChangedStayed", otherFailed) : "")
              + (outside.Count > 0 ? " " + UserMessages.SetOutside(outside) : "")
            : RestartNeeded ? L.Plural("TweaksChangedRestart", result.Applied) : L.Plural("TweaksChangedUndo", result.Applied);
        var stats = new List<DoneStat> { new(Format.Num(result.Applied), L.Plural("TweaksStatChanged", result.Applied)) };
        if (result.Failed > 0) stats.Add(new(Format.Num(result.Failed), L.T("TweaksStatNotChanged")));
        stats.Add(new(RestartNeeded ? L.T("TweaksRestartNeeded") : L.T("TweaksRestartNotNeeded"), L.T("TweaksStatRestart")));
        return new RunSummary(sub, stats, 0, result.HistoryEntryId);
    }

    /// <summary>The flow's round button: on the results it applies (asking first for Expert changes); a running apply
    /// can't be stopped halfway, so the button does nothing then; otherwise Scan / Stop / Done as usual.</summary>
    [RelayCommand]
    private async Task FlowPrimaryAsync()
    {
        var flow = Flow!;
        switch (flow.State)
        {
            case FlowState.Results: await StartApplyAsync(); break;
            case FlowState.Running: break;
            default: await flow.PrimaryCommand.ExecuteAsync(null); break;
        }
    }

    /// <summary>Apply from the results or the review: runs the flow (running → done). With nothing pending it opens the
    /// review instead; Expert changes open the second confirmation first.</summary>
    [RelayCommand]
    private async Task StartApplyAsync()
    {
        if (IsApplying) return;
        if (Context.Helper?.BlocksActions == true) { await Context.Helper.RequestAsync(); return; }
        if (!HasPending)
        {
            if (!IsReviewOpen) OpenReview(null);
            return;
        }
        if (PendingHasExpert) { IsApplyConfirmOpen = true; Sound.Play(SoundEvent.Open); return; }
        await RunFlowAsync();
    }

    private async Task RunFlowAsync()
    {
        IsReviewOpen = false;
        if (Flow is { } flow && flow.RunCommand.CanExecute(null)) await flow.RunCommand.ExecuteAsync(null);
        else await ApplyNowAsync();
    }

    private void OnFlowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ModuleFlowViewModel.State)) return;
        switch (Flow!.State)
        {
            case FlowState.Idle:
                // Start over / Done: back to the landing, nothing staged.
                IsReviewOpen = false;
                DiscardAll();
                break;
            case FlowState.Running:
            case FlowState.Error:
                IsReviewOpen = false;
                break;
        }
    }

    // ---------- settings file (save on one PC, load on another) ----------

    /// <summary>Every setting as the switches show it now (staged changes included), for Tweaks › Settings file › Save.
    /// Settings that couldn't be read on this PC are left out: the file would otherwise say "off" for them, and loading it
    /// elsewhere would turn them off.</summary>
    public string SaveProfile(string? appVersion = null) =>
        TweakProfile.Write(_all.Where(t => t.IsKnown).Select(t => (t.Id, t.IsOn)), Context.Clock.Now, appVersion);

    /// <summary>A saved file was written: says so (the page wrote it to <paramref name="fileName"/>), and how many settings
    /// were left out because they couldn't be read.</summary>
    public void ProfileSaved(string fileName)
    {
        int unread = _all.Count(t => !t.IsKnown);
        var text = L.T("TweaksProfileSaved", _all.Count - unread, fileName);
        if (unread > 0) text += L.Plural("TweaksProfileUnread", unread);
        Message = UserMessages.Success(text);
        Sound.Play(SoundEvent.Done);
    }

    /// <summary>Makes the switches match the file where it differs from Windows, as pending changes, and shows them
    /// (filter Changed). Nothing is applied. A staged change the file has at Windows' state is undone (and counted).
    /// Expert settings stay out while Expert mode is off; settings that couldn't be read on this PC are never staged;
    /// ids not in the list (not in this version, or not for this PC) are counted and skipped. Returns how many settings
    /// are pending because of the file.</summary>
    public int LoadProfile(string json)
    {
        IReadOnlyDictionary<string, bool> wanted;
        try { wanted = TweakProfile.Read(json); }
        catch (FormatException e)
        {
            Message = UserMessages.Failure(e.Message);
            Sound.Play(SoundEvent.Error);
            return 0;
        }
        var listed = _all.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        int notHere = wanted.Keys.Count(k => !listed.Contains(k));
        int staged = 0, reverted = 0, expertLeft = 0, unread = 0;
        foreach (var t in _all)
        {
            if (!wanted.TryGetValue(t.Id, out var on)) continue;
            if (!t.IsKnown) { unread++; continue; }
            if (on == t.Model.IsOn)
            {
                // Windows already matches the file: a change staged here would undo that, so it goes.
                if (!t.IsPending) continue;
                t.Discard();
                PendingChanges.Remove(t);
                reverted++;
                continue;
            }
            if (!t.CanChange) { expertLeft++; continue; }
            t.Set(on); // differs from Windows, so it is pending now
            if (!PendingChanges.Contains(t)) PendingChanges.Add(t);
            staged++;
        }
        // "Already matches" only when every setting in the file was compared with Windows and none differs.
        var text = staged > 0 ? L.Plural("TweaksProfileStaged", staged)
            : unread == 0 && expertLeft == 0 && notHere == 0 ? L.T("TweaksProfileNothing")
            : L.T("TweaksProfileNoneStaged");
        if (reverted > 0) text += L.Plural("TweaksProfileReverted", reverted);
        if (expertLeft > 0) text += L.Plural("TweaksProfileExpertLeft", expertLeft);
        if (unread > 0) text += L.Plural("TweaksProfileUnread", unread);
        if (notHere > 0) text += L.Plural("TweaksProfileUnknown", notHere);
        Message = staged > 0 ? UserMessages.Success(text) : text;
        if (staged > 0)
        {
            SearchText = "";
            SelectedGroup = null;
            Filter = TweakFilter.Changed;
        }
        // The filter setter does nothing when it is already Changed, and the category column must still follow.
        RebuildCategories();
        Rebuild();
        NotifyPending();
        Sound.Play(staged > 0 ? SoundEvent.Done : SoundEvent.Tock);
        return staged;
    }

    /// <summary>The page couldn't read or write the file.</summary>
    public void ProfileFailed(bool saving)
    {
        Message = UserMessages.Failure(L.T(saving ? "TweaksProfileWriteFailed" : "TweaksProfileReadFailed"));
        Sound.Play(SoundEvent.Error);
    }

    // ---------- review ----------

    /// <summary>Opens the review over the results. <paramref name="key"/>: a result card's area, a group name, or null.</summary>
    [RelayCommand]
    private void OpenReview(string? key)
    {
        SearchText = "";
        bool anyRecommended = _all.Any(t => Visible(t) && t.HasRecommendation);
        var area = TweakGroups.Areas.FirstOrDefault(a => a.Key == key);
        Filter = anyRecommended && (area is null || _all.Any(t => Visible(t) && t.HasRecommendation && AreaKey(t) == area.Key))
            ? TweakFilter.Recommended
            : TweakFilter.All;
        TweakCategoryViewModel? pick =
            key is not null && Categories.FirstOrDefault(c => c.Name == key) is { } byName ? byName
            : area is not null ? Categories.Where(c => c.Style.AreaKey == area.Key).OrderByDescending(c => c.Pending > 0).FirstOrDefault()
            : Categories.FirstOrDefault(c => c.Pending > 0) ?? Categories.FirstOrDefault();
        SelectedGroup = pick?.Name;
        IsReviewOpen = true;
        Sound.Play(SoundEvent.Tock);
    }

    [RelayCommand]
    private void CloseReview()
    {
        if (!IsReviewOpen) return;
        IsReviewOpen = false;
        Sound.Play(SoundEvent.Tock);
    }

    // ---------- expert mode ----------

    /// <summary>The Expert mode switch: turning on asks first; turning off is immediate and drops pending Expert changes.</summary>
    [RelayCommand]
    private void ToggleExpertMode()
    {
        if (ExpertMode) { Context.Preferences.ExpertMode = false; return; }
        IsExpertConfirmOpen = true;
        Sound.Play(SoundEvent.Open);
    }

    [RelayCommand]
    private void ConfirmExpertMode()
    {
        IsExpertConfirmOpen = false;
        Context.Preferences.ExpertMode = true;
    }

    [RelayCommand]
    private void CancelExpertMode()
    {
        IsExpertConfirmOpen = false;
        Sound.Play(SoundEvent.Close);
    }

    private void OnPreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PreferencesViewModel.ExpertMode)) return;
        if (!ExpertMode)
        {
            foreach (var t in PendingChanges.Where(p => p.IsExpert).ToList()) { t.Discard(); PendingChanges.Remove(t); }
            IsApplyConfirmOpen = false;
        }
        foreach (var t in _all) t.NotifyGate();
        OnPropertyChanged(nameof(ExpertMode));
        OnPropertyChanged(nameof(HiddenExpertCount));
        OnPropertyChanged(nameof(VisibleCount));
        RebuildCategories();
        Rebuild();
        NotifyPending();
    }

    // ---------- apply ----------

    private bool CanApply() => HasPending && !IsApplying;

    /// <summary>Applies pending changes, or opens the second confirmation when any is an Expert item.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (PendingHasExpert) { IsApplyConfirmOpen = true; Sound.Play(SoundEvent.Open); return; }
        await ApplyNowAsync();
    }

    /// <summary>"Apply anyway" in the Expert confirmation: through the flow when it is on its results, else directly.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ConfirmApplyAsync()
    {
        IsApplyConfirmOpen = false;
        if (Flow?.State == FlowState.Results) await RunFlowAsync();
        else await ApplyNowAsync();
    }

    [RelayCommand]
    private void CancelApply() => IsApplyConfirmOpen = false;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Discard() => DiscardAll();

    private void DiscardAll()
    {
        if (PendingChanges.Count == 0) return;
        foreach (var t in PendingChanges.ToList()) t.Discard();
        PendingChanges.Clear();
        NotifyPending();
    }

    private async Task ApplyNowAsync()
    {
        var pending = PendingChanges.ToList();
        if (pending.Count == 0) return;
        if (Context.Helper?.BlocksActions == true) { await Context.Helper.RequestAsync(); return; }
        Sound.Play(SoundEvent.Sweep);
        try
        {
            var result = await ApplyCoreAsync(pending, new UiProgress<double>(p => Progress = p), CancellationToken.None);
            var outside = result.SetOutside ?? [];
            Message = result.Failed == 0
                ? UserMessages.Success(L.Plural("TweaksApplied", result.Applied) + (RestartNeeded ? L.T("RestartToFinish") : ""))
                : outside.Count == result.Failed
                    ? UserMessages.Failure(L.T("TweaksAppliedSome", Format.Num(result.Applied)) + " " + UserMessages.SetOutside(outside))
                    : UserMessages.Failure(L.T("TweaksAppliedFailed", Format.Num(result.Applied), Format.Num(result.Failed))
                        + (outside.Count > 0 ? " " + UserMessages.SetOutside(outside) : ""));
            Sound.Play(result.Failed == 0 ? SoundEvent.Done : SoundEvent.Error);
        }
        catch (Exception e)
        {
            Message = HelperNoticeViewModel.Fail(Context.Helper, e, Id);
            Sound.Play(SoundEvent.Error);
        }
    }

    /// <summary>Applies <paramref name="pending"/> through the service (the helper journals each change and makes or
    /// reuses a restore point first); failed ones go back to their old state.</summary>
    private async Task<ApplyResult> ApplyCoreAsync(IReadOnlyList<TweakItemViewModel> pending, IProgress<double> progress, CancellationToken ct)
    {
        IsApplying = true;
        Progress = 0;
        try
        {
            var result = await Context.Services.Tweaks.ApplyAsync(pending.Select(t => new TweakChange(t.Id, t.IsOn)).ToList(), progress, ct);
            var failed = result.FailedIds.ToHashSet();
            foreach (var t in pending)
            {
                if (failed.Contains(t.Id)) t.Discard(); else t.Commit();
                PendingChanges.Remove(t);
            }
            RestartNeeded |= result.RestartNeeded || pending.Any(t => !failed.Contains(t.Id) && t.RequiresRestart);
            return result;
        }
        finally
        {
            IsApplying = false;
            Progress = 0;
            NotifyPending();
        }
    }

    // ---------- helpers ----------

    private bool Visible(TweakItemViewModel t) => !t.IsExpert || ExpertMode;

    private bool InFilter(TweakItemViewModel t) => Filter switch
    {
        TweakFilter.Recommended => t.HasRecommendation,
        TweakFilter.Changed => t.IsPending,
        _ => true,
    };

    /// <summary>The switch list: the selected group (or all), under the filter; a search looks through every group.</summary>
    private void Rebuild()
    {
        var s = SearchText.Trim();
        Groups.Clear();
        var q = _all.Where(t => Visible(t) && InFilter(t));
        if (s.Length > 0) q = q.Where(t => t.Name.Contains(s, StringComparison.OrdinalIgnoreCase) || t.Description.Contains(s, StringComparison.OrdinalIgnoreCase) || t.Group.Contains(s, StringComparison.OrdinalIgnoreCase));
        else if (SelectedGroup is { } g) q = q.Where(t => t.Group == g);
        foreach (var grp in q.GroupBy(t => t.Group)) Groups.Add(new TweakGroupViewModel(grp.Key, grp.ToList()));
        OnPropertyChanged(nameof(ListTitle));
        OnPropertyChanged(nameof(ListNote));
    }

    /// <summary>The category column for the current filter, in result-card (area) order.</summary>
    private void RebuildCategories()
    {
        var shown = _all.Where(t => Visible(t) && InFilter(t)).ToList();
        var names = GroupNames.Where(g => shown.Any(t => t.Group == g)).OrderBy(TweakGroups.AreaIndex).ToList();
        if (Categories.Select(c => c.Name).SequenceEqual(names)) { UpdateCounts(); return; }
        Categories.Clear();
        foreach (var n in names) Categories.Add(new TweakCategoryViewModel(n));
        UpdateCounts();
        if (SelectedGroup is { } sel && !names.Contains(sel)) SelectedGroup = names.FirstOrDefault();
    }

    private void UpdateCounts()
    {
        foreach (var c in Categories)
        {
            c.Total = _all.Count(t => t.Group == c.Name && Visible(t) && InFilter(t));
            c.Pending = PendingChanges.Count(p => p.Group == c.Name);
        }
    }

    private void NotifyPending()
    {
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(PendingHasExpert));
        OnPropertyChanged(nameof(PendingText));
        OnPropertyChanged(nameof(ApplyLabel));
        OnPropertyChanged(nameof(ListNote));
        UpdateCounts();
        if (Flow is { State: FlowState.Results } flow)
            foreach (var card in flow.Cards) card.Value = PendingIn(card.Key);
        ApplyCommand.NotifyCanExecuteChanged();
        ConfirmApplyCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Synchronous IProgress that remembers whether anything was reported.</summary>
    private sealed class Relay<T>(Action<T> report) : IProgress<T>
    {
        public bool Used { get; private set; }

        public void Report(T value)
        {
            Used = true;
            report(value);
        }
    }

    /// <summary>The flow's scan and run are Tweaks' own: read every setting, then apply the pending changes.</summary>
    private sealed class TweakScan(TweaksViewModel owner) : IScanService
    {
        public Task<ModuleScanResult> ScanAsync(ModuleId module, IProgress<ScanProgress> progress, CancellationToken ct) => owner.ScanAsync(progress, ct);

        public Task<RunSummary> RunAsync(ModuleId module, IReadOnlyCollection<string> selectedItemIds, IProgress<RunProgress> progress, CancellationToken ct) => owner.RunAsync(progress, ct);

        public Task<IReadOnlyList<Recommendation>> GetRecommendationsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Recommendation>>([]);
    }
}
