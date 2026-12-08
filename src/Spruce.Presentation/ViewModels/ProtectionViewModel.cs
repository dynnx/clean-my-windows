using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

public sealed partial class ProtectionViewModel : ModuleViewModelBase
{
    public ProtectionViewModel(ModuleContext context) : base(ModuleId.Protection, context)
    {
        Malware = new MalwareViewModel(context.Services.Protection, context.Sound, context.Clock, context.Helper);
        Privacy = new PrivacyViewModel(context.Services.Protection, context.Preferences, context.Sound, context.Helper);
    }

    public override IReadOnlyList<TabItem> Tabs { get; } = [new("", L.T("TabOverview")), new("malware", L.T("ProtTabMalware")), new("privacy", L.T("ProtTabPrivacy"))];

    public MalwareViewModel Malware { get; }
    public PrivacyViewModel Privacy { get; }

    protected override Task OnFirstActivateAsync() => Malware.LoadAsync();

    protected override Task OnTabSelectedAsync(string tab) => tab switch
    {
        "malware" => Malware.LoadAsync(),
        "privacy" => Privacy.LoadAsync(),
        _ => Task.CompletedTask,
    };
}

/// <summary>Microsoft Defender, dressed in our Protection screen. <paramref name="helper"/>: where removing threats
/// without administrator rights offers to restart as administrator.</summary>
public sealed partial class MalwareViewModel(IProtectionService service, ISoundService sound, IClock clock, HelperNoticeViewModel? helper = null) : ObservableObject
{
    private CancellationTokenSource? _cts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(DefinitionsText), nameof(LastScanText), nameof(DefinitionsOld))]
    public partial DefenderStatus? Status { get; set; }

    [ObservableProperty] public partial DefenderScanKind ScanKind { get; set; } = DefenderScanKind.Quick;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(StopCommand), nameof(UpdateDefinitionsCommand), nameof(RemoveThreatsCommand))]
    public partial bool IsScanning { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string Ticker { get; set; } = "";
    [ObservableProperty] public partial string? ResultText { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateDefinitionsCommand))]
    public partial bool IsUpdating { get; set; }

    public ObservableCollection<Selectable<Threat>> Threats { get; } = [];
    public bool HasThreats => Threats.Count > 0;

    public string StatusText => Status is null ? L.T("ProtChecking")
        : !Status.Available ? L.T("ProtUnavailable")
        : Status.RealTimeOn ? L.T("ProtRealTimeOn") : L.T("ProtRealTimeOff");

    public string DefinitionsText => Status is null ? "" : L.T("ProtDefinitions", Status.DefinitionsVersion, Format.Ago(Status.DefinitionsDate, clock.Now));
    public string LastScanText => Status?.LastScan is { } d ? L.T("ProtLastScan", Format.Ago(d, clock.Now)) : L.T("ProtNeverScanned");
    /// <summary>Definitions older than 3 days (FEATURES.md §10).</summary>
    public bool DefinitionsOld => Status is not null && clock.Now - Status.DefinitionsDate > TimeSpan.FromDays(3);

    public async Task LoadAsync()
    {
        try { Status = await service.GetDefenderStatusAsync(CancellationToken.None); }
        catch (Exception e) { Message = UserMessages.Error(e); }
    }

    private bool CanScan() => !IsScanning;

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        _cts = new CancellationTokenSource();
        var cts = _cts;
        IsScanning = true;
        Progress = 0;
        Threats.Clear();
        ResultText = null;
        sound.Play(SoundEvent.Scan);
        try
        {
            var r = await service.RunDefenderScanAsync(ScanKind, new UiProgress<ScanProgress>(p =>
            {
                if (cts.IsCancellationRequested) return;
                Progress = p.Fraction;
                Ticker = Format.MiddleTrim(p.Ticker);
            }), cts.Token);
            foreach (var t in r.Threats)
                Threats.Add(new Selectable<Threat>(t, true) { Status = t.LocationHidden ? HiddenLocationText : null });
            ResultText = ScanResultText(r);
            sound.Play(SoundEvent.Found);
            Status = await service.GetDefenderStatusAsync(CancellationToken.None);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { ResultText = L.T("ProtScanStopped"); }
        // Quick and full scans run through the helper: without it, the helper sheet says what is needed.
        catch (Exception e) { Message = HelperNoticeViewModel.Fail(helper, e, ModuleId.Protection); sound.Play(SoundEvent.Error); }
        finally
        {
            IsScanning = false;
            Ticker = "";
            OnPropertyChanged(nameof(HasThreats));
        }
    }

    /// <summary>The line under a threat whose location the helper left out: it is outside this account, and only an
    /// administrator may see other accounts' paths (docs/HELPER.md §3).</summary>
    public static string HiddenLocationText => L.T("ProtHiddenLocation");

    /// <summary>What a scan found, saying so when some (or all) threats are outside this account.</summary>
    public static string ScanResultText(DefenderScanResult r)
    {
        // Defender doesn't report how many items it checked through the helper (0): leave the count out then.
        var scanned = r.ItemsScanned > 0;
        if (r.Threats.Count == 0) return scanned ? L.Plural("ProtNoThreatsIn", r.ItemsScanned) : L.T("ProtNoThreats");
        var text = scanned
            ? L.Plural("ProtThreatsFoundIn", r.Threats.Count, Format.Num(r.ItemsScanned))
            : L.Plural("ProtThreatsFound", r.Threats.Count);
        var hidden = r.Threats.Count(t => t.LocationHidden);
        if (hidden == r.Threats.Count) text += L.Plural("ProtAllHidden", hidden);
        else if (hidden > 0) text += L.Plural("ProtSomeHidden", hidden);
        return text;
    }

    [RelayCommand(CanExecute = nameof(IsScanning))]
    private void Stop()
    {
        _cts?.Cancel();
        sound.Play(SoundEvent.Tock);
    }

    private bool CanRemove() => !IsScanning;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveThreatsAsync()
    {
        var picked = Threats.Where(t => t.IsSelected).ToList();
        if (picked.Count == 0) return;
        sound.Play(SoundEvent.Sweep);
        try
        {
            var r = await service.RemoveThreatsAsync(picked.Select(t => t.Model.Id).ToList(), CancellationToken.None);
            foreach (var t in picked) Threats.Remove(t);
            Message = UserMessages.Success(L.Plural("ProtRemovedThreats", r.Succeeded));
            sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { Message = HelperNoticeViewModel.Fail(helper, e, ModuleId.Protection); sound.Play(SoundEvent.Error); }
        OnPropertyChanged(nameof(HasThreats));
    }

    private bool CanUpdate() => !IsScanning && !IsUpdating;

    [RelayCommand(CanExecute = nameof(CanUpdate))]
    private async Task UpdateDefinitionsAsync()
    {
        IsUpdating = true;
        try
        {
            Status = await service.UpdateDefinitionsAsync(CancellationToken.None);
            Message = UserMessages.Success(L.T("ProtDefinitionsUpToDate"));
        }
        catch (Exception e) { Message = UserMessages.Error(e); sound.Play(SoundEvent.Error); }
        finally { IsUpdating = false; }
    }
}

public sealed partial class PrivacyItemViewModel(PrivacyItem model) : ObservableObject
{
    public PrivacyItem Model { get; } = model;
    public string Name => Model.Name;
    public string Description => Model.Description;
    public Risk Risk => Model.Risk;
    public bool IsExpert => Model.Risk == Risk.Expert;
    /// <summary>Already in the protected state: shown with a check, not selectable.</summary>
    [ObservableProperty] public partial bool IsProtected { get; set; } = model.AlreadyProtected;
    [ObservableProperty] public partial bool IsSelected { get; set; } = model.Known && model.SelectedByDefault && !model.AlreadyProtected;
    /// <summary>False when its state couldn't be read on this PC: shown with a note and can't be picked.</summary>
    public bool CanChange => Model.Known;
    public string? UnreadNote => Model.Known ? null : L.T("SettingUnread");

    partial void OnIsSelectedChanged(bool value) { if (value && !Model.Known) IsSelected = false; }
}

public sealed record PrivacyGroup(string Name, IReadOnlyList<PrivacyItemViewModel> Items);

public sealed partial class PrivacyViewModel : ObservableObject
{
    private readonly IProtectionService _service;
    private readonly PreferencesViewModel _prefs;
    private readonly ISoundService _sound;
    private List<PrivacyItemViewModel> _all = [];
    private bool _loaded, _loading, _rereadWanted, _rereading;

    private readonly HelperNoticeViewModel? _helper;

    public PrivacyViewModel(IProtectionService service, PreferencesViewModel prefs, ISoundService sound, HelperNoticeViewModel? helper = null)
    {
        _helper = helper;
        _service = service;
        _prefs = prefs;
        _sound = sound;
        _prefs.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PreferencesViewModel.ExpertMode)) Rebuild(); };
        // The notice lives as long as the app, and so does this page (the shell keeps its modules): no unsubscribe.
        if (helper is not null) helper.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(HelperNoticeViewModel.Issue)) _ = RereadUnreadAsync(); };
    }

    /// <summary>Visible groups. Expert items appear only in Expert mode.</summary>
    public ObservableCollection<PrivacyGroup> Groups { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    /// <summary>Set when the selection holds Expert items and Apply was pressed once: show the red second confirmation.</summary>
    [ObservableProperty] public partial bool NeedsExpertConfirm { get; set; }

    public int SelectedCount => Visible.Count(i => i.IsSelected && !i.IsProtected);
    private IEnumerable<PrivacyItemViewModel> Visible => _all.Where(i => !i.IsExpert || _prefs.ExpertMode);

    public async Task LoadAsync()
    {
        if (_loaded || _loading) return;
        _loading = true;
        try
        {
            var items = await _service.GetPrivacyItemsAsync(CancellationToken.None);
            _all = items.Select(Track).ToList();
            _loaded = true;
            Rebuild();
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
        finally { _loading = false; }
        // The helper came back while this first read ran: that read may predate it, so read the unread items again.
        if (_rereadWanted) await RereadUnreadAsync();
    }

    private PrivacyItemViewModel Track(PrivacyItem model)
    {
        var item = new PrivacyItemViewModel(model);
        item.PropertyChanged += (_, _) => { OnPropertyChanged(nameof(SelectedCount)); ApplyCommand.NotifyCanExecuteChanged(); };
        return item;
    }

    /// <summary>The helper came back while the app runs (its notice went to None, no restart needed): items whose state
    /// couldn't be read are read again, so they stop being locked. Only the unread items are replaced, and they come in
    /// unticked: the list never grows a selection the user didn't make. The items that were read keep their ticks. While
    /// Protect runs, the re-read waits for it to finish. If the re-read fails, the list stays as it was.</summary>
    private async Task RereadUnreadAsync()
    {
        if (_rereading || _helper?.Issue != HelperIssue.None) return;
        if (_loading) { _rereadWanted = true; return; } // the list is still empty; LoadAsync re-reads when it finishes
        if (!_all.Any(i => !i.Model.Known)) return;
        if (IsBusy) { _rereadWanted = true; return; }
        _rereadWanted = false;
        _rereading = true; // Protect waits for the re-read (not IsBusy: that shows "Applying")
        ApplyCommand.NotifyCanExecuteChanged();
        try
        {
            var fresh = await _service.GetPrivacyItemsAsync(CancellationToken.None);
            var read = new Dictionary<string, PrivacyItemViewModel>();
            foreach (var i in _all) if (i.Model.Known) read.TryAdd(i.Model.Id, i);
            _all = fresh.Select(m => read.TryGetValue(m.Id, out var item) ? item : Unticked(Track(m))).ToList();
            Rebuild();
        }
        catch (Exception) { /* keep the list as it was; a restart reads it again */ }
        finally { _rereading = false; ApplyCommand.NotifyCanExecuteChanged(); }
    }

    private static PrivacyItemViewModel Unticked(PrivacyItemViewModel item) { item.IsSelected = false; return item; }

    private void Rebuild()
    {
        Groups.Clear();
        foreach (var g in Visible.GroupBy(i => i.Model.Group)) Groups.Add(new PrivacyGroup(g.Key, g.ToList()));
        OnPropertyChanged(nameof(SelectedCount));
    }

    private bool CanApply() => !IsBusy && !_rereading && SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var picked = Visible.Where(i => i.IsSelected && !i.IsProtected).ToList();
        if (picked.Count == 0) return;
        if (picked.Any(i => i.IsExpert) && !NeedsExpertConfirm) { NeedsExpertConfirm = true; _sound.Play(SoundEvent.Open); return; }
        NeedsExpertConfirm = false;
        IsBusy = true;
        _sound.Play(SoundEvent.Sweep);
        try
        {
            var r = await _service.ApplyPrivacyAsync(picked.Select(i => i.Model.Id).ToList(), new UiProgress<double>(p => Progress = p), CancellationToken.None);
            foreach (var i in picked) { i.IsProtected = true; i.IsSelected = false; }
            Message = UserMessages.Success(L.Plural("ProtPrivacyApplied", r.Succeeded) + (r.RestartNeeded ? L.T("RestartToFinish") : ""));
            _sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { Message = HelperNoticeViewModel.Fail(_helper, e, ModuleId.Protection); _sound.Play(SoundEvent.Error); }
        finally
        {
            IsBusy = false; Progress = 0;
            if (_rereadWanted) _ = RereadUnreadAsync();
        }
    }

    [RelayCommand]
    private void CancelExpertConfirm() => NeedsExpertConfirm = false;
}
