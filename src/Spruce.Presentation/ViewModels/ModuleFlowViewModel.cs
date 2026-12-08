using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

/// <summary>A scan service that can leave parts of a module's scan out (Configure Scan). The flow uses it when the scan
/// service implements it; otherwise it scans everything and drops the parts left out from the result.</summary>
public interface IScopedScanService
{
    Task<ModuleScanResult> ScanAsync(ModuleId module, ScanScope scope, IProgress<ScanProgress> progress, CancellationToken ct);
}

/// <summary>One tick box in the Configure Scan sheet.</summary>
public sealed partial class ScanPartChoice(ScanPart part, bool included) : ObservableObject
{
    public ScanPart Part { get; } = part;
    public string Key => Part.Key;
    public string Label => Part.Label;
    [ObservableProperty] public partial bool IsIncluded { get; set; } = included;
}

/// <summary>The standard module flow (DESIGN.md §1): landing → scanning → results → (review) → running → done.</summary>
public enum FlowState { Idle, Scanning, Results, Review, Running, Done, Error }

public sealed partial class ResultCardViewModel : ObservableObject
{
    public ResultCardViewModel(ResultCard model)
    {
        Model = model;
        Value = model.Value ?? 0;
    }

    public ResultCard Model { get; }
    public string Key => Model.Key;
    public string Label => Model.Label;
    public string Sub => Model.Sub;
    public double? Ring => Model.Ring;
    public bool HasRing => Model.Ring is not null;
    public bool HasReview => Model.HasReview;
    public bool IsBytes => Model.Unit == "bytes";

    /// <summary>The card's full value (follows the Review selection when the card has review items).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayValue), nameof(ValueText), nameof(UnitText))]
    public partial long Value { get; set; }

    /// <summary>0..1 while running; the number counts down to 0 as this rises.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayValue), nameof(ValueText), nameof(UnitText))]
    public partial double RunFraction { get; set; }

    /// <summary>Card finished in the run: show the small check.</summary>
    [ObservableProperty] public partial bool IsDone { get; set; }

    public long DisplayValue => (long)Math.Round(Value * (1 - Math.Clamp(RunFraction, 0, 1)));

    /// <summary>The big number. Text replaces it for cards like "No threats".</summary>
    public string ValueText => Model.Text is { } t && Model.Value is null
        ? t
        : IsBytes ? Format.BytesParts(DisplayValue).Number : Format.Num(DisplayValue);

    public string? UnitText => Model.Text is not null && Model.Value is null
        ? null
        : IsBytes ? Format.BytesParts(DisplayValue).Unit : Model.Unit;
}

public sealed partial class ModuleFlowViewModel : ObservableObject
{
    private readonly IScanService _scan;
    private readonly ISoundService _sound;
    private readonly IClock _clock;
    private readonly Func<bool> _isHoliday;
    private readonly Func<long> _millis;
    private CancellationTokenSource? _cts;
    private int _generation;
    private long? _lastTick;
    private IReadOnlyList<ReviewCategory> _categories = [];
    /// <summary>The scope left every review category of this scan out: a run has nothing to do.</summary>
    private bool _scopedOutAll;

    public ModuleFlowViewModel(
        ModuleDescriptor module,
        IScanService scan,
        ISoundService sound,
        IClock clock,
        Func<bool> isHoliday,
        Func<long>? millis = null)
    {
        Module = module;
        _scan = scan;
        _sound = sound;
        _clock = clock;
        _isHoliday = isHoliday;
        _millis = millis ?? (() => Environment.TickCount64);
    }

    public ModuleDescriptor Module { get; }

    /// <summary>The helper notice: while it blocks actions (example data, helper missing), the Clean / Run button says
    /// what is needed and opens it instead of running (POLISH_PLAN 0.13).</summary>
    public HelperNoticeViewModel? Helper
    {
        get => _helper;
        set
        {
            if (_helper == value) return;
            if (_helper is not null) _helper.PropertyChanged -= OnHelperChanged;
            _helper = value;
            if (_helper is not null) _helper.PropertyChanged += OnHelperChanged;
            OnPropertyChanged(nameof(PrimaryLabel));
            OnPropertyChanged(nameof(NeedsHelper));
        }
    }

    private HelperNoticeViewModel? _helper;

    /// <summary>Clean / Run would run on example data: they open the helper notice instead.</summary>
    public bool NeedsHelper => _helper?.BlocksActions == true;

    private void OnHelperChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(HelperNoticeViewModel.BlocksActions)) return;
        OnPropertyChanged(nameof(PrimaryLabel));
        OnPropertyChanged(nameof(NeedsHelper));
    }

    /// <summary>Where Configure Scan's choice is kept (the shell's preferences). Null: the scan always covers everything.</summary>
    public PreferencesViewModel? Preferences { get; set; }

    /// <summary>The parts Configure Scan offers for this module (none: no Configure Scan pill).</summary>
    public IReadOnlyList<ScanPart> ScanParts => ModuleCatalog.ScanParts(Module.Id);

    /// <summary>The landing shows "Configure Scan" (a module whose scan has more than one part).</summary>
    public bool CanConfigureScan => ScanParts.Count > 1;

    /// <summary>What the next scan covers.</summary>
    public ScanScope Scope => Preferences?.ScanScopeFor(Module.Id) ?? ScanScope.Everything(Module.Id);

    /// <summary>The Configure Scan sheet is open.</summary>
    [ObservableProperty] public partial bool IsConfigureOpen { get; set; }

    /// <summary>The sheet's tick boxes (rebuilt each time it opens from the saved scope).</summary>
    public ObservableCollection<ScanPartChoice> ConfigureParts { get; } = [];

    /// <summary>Opens Configure Scan with the saved choice ticked.</summary>
    [RelayCommand]
    private void OpenConfigure()
    {
        if (!CanConfigureScan || IsBusy) return;
        foreach (var c in ConfigureParts) c.PropertyChanged -= OnChoiceChanged;
        ConfigureParts.Clear();
        var scope = Scope;
        foreach (var part in ScanParts)
        {
            var c = new ScanPartChoice(part, scope.Includes(part.Key));
            c.PropertyChanged += OnChoiceChanged;
            ConfigureParts.Add(c);
        }
        SaveConfigureCommand.NotifyCanExecuteChanged();
        IsConfigureOpen = true;
        _sound.Play(SoundEvent.Open);
    }

    private void OnChoiceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => SaveConfigureCommand.NotifyCanExecuteChanged();

    /// <summary>At least one part stays in the scan.</summary>
    private bool CanSaveConfigure() => ConfigureParts.Any(c => c.IsIncluded);

    /// <summary>Saves the ticked parts as this module's scan scope and closes the sheet.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveConfigure))]
    private void SaveConfigure()
    {
        if (!CanSaveConfigure()) return;
        Preferences?.SetScanScope(new ScanScope(Module.Id, ConfigureParts.Where(c => !c.IsIncluded).Select(c => c.Key).ToArray()));
        IsConfigureOpen = false;
        OnPropertyChanged(nameof(Scope));
        _sound.Play(SoundEvent.Close);
    }

    [RelayCommand]
    private void CancelConfigure()
    {
        if (!IsConfigureOpen) return;
        IsConfigureOpen = false;
        _sound.Play(SoundEvent.Close);
    }

    /// <summary>Ticks every part again (the sheet's "Select all"; saved with Save).</summary>
    [RelayCommand]
    private void IncludeAllParts()
    {
        foreach (var c in ConfigureParts) c.IsIncluded = true;
    }

    /// <summary>Set false to skip the faint per-path ticks (they are throttled to 8 per second).</summary>
    public bool PlayScanTicks { get; set; } = true;

    /// <summary>Raised when a run finished (e.g. Cleanup refreshes its held list, the shell refreshes recommendations).</summary>
    public event EventHandler<RunSummary>? RunCompleted;

    /// <summary>Raised when a scan produced results.</summary>
    public event EventHandler<ModuleScanResult>? ScanCompleted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryLabel), nameof(IsBusy), nameof(IsLanding), nameof(ShowCards), nameof(ShowReview), nameof(ShowDone), nameof(ShowError), nameof(ArtState), nameof(IsArtSmall))]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(StopCommand), nameof(RunCommand), nameof(BackCommand), nameof(DoneCommand), nameof(PrimaryCommand), nameof(OpenReviewCommand))]
    public partial FlowState State { get; set; }

    /// <summary>0..1: scan progress while Scanning, overall run progress while Running.</summary>
    [ObservableProperty] public partial double Progress { get; set; }

    /// <summary>The path ticker under the button.</summary>
    [ObservableProperty] public partial string Ticker { get; set; } = "";

    [ObservableProperty] public partial string ResultTitle { get; set; } = "";
    [ObservableProperty] public partial string ResultSub { get; set; } = "";
    [ObservableProperty] public partial ReviewViewModel? Review { get; set; }
    [ObservableProperty] public partial string DoneTitle { get; set; } = "";
    [ObservableProperty] public partial string DoneSub { get; set; } = "";
    [ObservableProperty] public partial string ErrorMessage { get; set; } = "";
    [ObservableProperty] public partial ModuleScanResult? LastResult { get; set; }

    public ObservableCollection<ResultCardViewModel> Cards { get; } = [];
    public ObservableCollection<DoneStat> DoneStats { get; } = [];

    public string Title => Module.Title;
    public string Sub => Module.SubFor(_isHoliday());

    /// <summary>Label of the big round button: Scan / Stop / Run (Clean, Protect…) / Done.</summary>
    public string PrimaryLabel => State switch
    {
        FlowState.Scanning or FlowState.Running => L.T("Stop"),
        FlowState.Results or FlowState.Review => NeedsHelper ? _helper!.ActionLabel : Module.RunLabel,
        FlowState.Done => L.T("Done"),
        FlowState.Error => L.T("FlowTryAgain"),
        _ => Module.ScanLabel,
    };

    public bool IsBusy => State is FlowState.Scanning or FlowState.Running;
    public bool IsLanding => State is FlowState.Idle or FlowState.Scanning;
    public bool ShowCards => State is FlowState.Results or FlowState.Running;
    public bool ShowReview => State == FlowState.Review;
    public bool ShowDone => State == FlowState.Done;
    public bool ShowError => State == FlowState.Error;
    /// <summary>Illustration state for the Lottie player: idle / scanning / done.</summary>
    public string ArtState => State switch { FlowState.Scanning or FlowState.Running => "scanning", FlowState.Done => "done", _ => "idle" };
    /// <summary>Illustration shrinks to 140 px and rises on results (DESIGN.md §5).</summary>
    public bool IsArtSmall => State is FlowState.Results or FlowState.Running or FlowState.Review;

    /// <summary>Called by the shell when the holiday theme changes (copy depends on it).</summary>
    public void RefreshTheme() => OnPropertyChanged(nameof(Sub));

    // ---------------- commands ----------------

    private bool CanScan() => State is FlowState.Idle or FlowState.Done or FlowState.Error;

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        if (!CanScan()) return;
        var gen = ++_generation;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        Cards.Clear();
        Review = null;
        ErrorMessage = "";
        Progress = 0;
        Ticker = "";
        State = FlowState.Scanning;
        _sound.Play(SoundEvent.Scan);

        var progress = new UiProgress<ScanProgress>(p =>
        {
            if (gen != _generation || State != FlowState.Scanning) return;
            Progress = Math.Clamp(p.Fraction, 0, 1);
            if (!string.IsNullOrEmpty(p.Ticker))
            {
                Ticker = Format.MiddleTrim(p.Ticker);
                MaybeTick();
            }
        });

        var scope = Scope;
        ModuleScanResult result;
        try
        {
            result = !scope.IsEverything && _scan is IScopedScanService scoped
                ? await scoped.ScanAsync(Module.Id, scope, progress, ct)
                : await _scan.ScanAsync(Module.Id, progress, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return; // Stop already moved us back to Idle.
        }
        catch (Exception e)
        {
            if (gen != _generation) return;
            Fail(e);
            return;
        }
        if (gen != _generation || State != FlowState.Scanning) return;

        _scopedOutAll = false;
        if (!scope.IsEverything)
        {
            var kept = Within(result, scope);
            _scopedOutAll = result.Categories.Count > 0 && kept.Categories.Count == 0;
            result = kept;
        }
        ShowResults(result);
        _sound.Play(SoundEvent.Found);
        ScanCompleted?.Invoke(this, result);
    }

    private bool CanStop() => State is FlowState.Scanning or FlowState.Running;

    /// <summary>Stop mid-scan returns to the landing screen; stop mid-run returns to the results (nothing more is run).</summary>
    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        if (!CanStop()) return;
        var wasRunning = State == FlowState.Running;
        _generation++;
        _cts?.Cancel();
        Ticker = "";
        if (wasRunning)
        {
            foreach (var c in Cards) { c.RunFraction = c.IsDone ? 1 : 0; }
            Progress = 1;
            State = FlowState.Results;
        }
        else
        {
            Progress = 0;
            State = FlowState.Idle;
        }
        _sound.Play(SoundEvent.Tock);
    }

    private bool CanRun() => State is FlowState.Results or FlowState.Review && (Review is null || Review.HasSelection || _categories.Count == 0);

    /// <summary>Run was pressed with Expert items ticked (Cleanup's Prefetch rule): the second confirmation PLAN.md §5
    /// rule 5 asks for is open. <see cref="ExpertPendingNames"/> lists them.</summary>
    [ObservableProperty] public partial bool IsExpertConfirmOpen { get; set; }

    public IReadOnlyList<string> ExpertPendingNames =>
        Review?.AllItems.Where(i => i.IsSelected && i.IsExpert).Select(i => i.Name).ToList() ?? [];

    private bool _expertConfirmed;

    [RelayCommand]
    private async Task ConfirmExpertRunAsync()
    {
        IsExpertConfirmOpen = false;
        _expertConfirmed = true;
        try { await RunAsync(); }
        finally { _expertConfirmed = false; }
    }

    [RelayCommand]
    private void CancelExpertRun() => IsExpertConfirmOpen = false;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (!CanRun()) return;
        if (!_expertConfirmed && ExpertPendingNames.Count > 0)
        {
            IsExpertConfirmOpen = true;
            _sound.Play(SoundEvent.Open);
            return;
        }
        if (NeedsHelper)
        {
            // Example data: say what's needed instead of pretending to clean.
            await _helper!.RequestAsync();
            return;
        }
        var gen = ++_generation;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        var selected = Review?.SelectedIds() ?? [];
        foreach (var c in Cards) { c.RunFraction = 0; c.IsDone = false; }
        Progress = 0;
        Ticker = "";
        State = FlowState.Running;
        _sound.Play(SoundEvent.Sweep);

        var progress = new UiProgress<RunProgress>(p =>
        {
            if (gen != _generation || State != FlowState.Running) return;
            var card = Cards.FirstOrDefault(c => c.Key == p.CardKey);
            if (card is not null)
            {
                card.RunFraction = Math.Clamp(p.Fraction, 0, 1);
                if (p.Fraction >= 1) card.IsDone = true;
            }
            if (!string.IsNullOrEmpty(p.Ticker)) Ticker = Format.MiddleTrim(p.Ticker);
            Progress = Cards.Count == 0 ? p.Fraction : Cards.Average(c => c.RunFraction);
        });

        RunSummary summary;
        try
        {
            // Every part with something to run was left out of this scan: run nothing (an empty selection would make
            // the service fall back to all of the scan's safe items, including the parts left out).
            summary = _scopedOutAll
                ? new RunSummary(L.T("RunNothingToDo"), [])
                : await _scan.RunAsync(Module.Id, selected, progress, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            if (gen != _generation) return;
            Fail(e);
            return;
        }
        if (gen != _generation || State != FlowState.Running) return;

        foreach (var c in Cards) { c.RunFraction = 1; c.IsDone = true; }
        Progress = 1;
        Ticker = "";
        DoneTitle = _isHoliday() ? L.T("FlowDoneTitleHoliday") : L.T("FlowDoneTitle");
        DoneSub = summary.Sub;
        DoneStats.Clear();
        foreach (var s in summary.Stats) DoneStats.Add(s);
        State = FlowState.Done;
        _sound.Play(SoundEvent.Done);
        RunCompleted?.Invoke(this, summary);
    }

    private bool CanBack() => State is FlowState.Review or FlowState.Results or FlowState.Error;

    /// <summary>Review → Results; Results → landing (start over); Error → landing.</summary>
    [RelayCommand(CanExecute = nameof(CanBack))]
    private void Back()
    {
        switch (State)
        {
            case FlowState.Review: State = FlowState.Results; break;
            case FlowState.Results: Reset(); break;
            case FlowState.Error: Reset(); break;
            default: return;
        }
        _sound.Play(SoundEvent.Tock);
    }

    private bool CanDone() => State == FlowState.Done;

    [RelayCommand(CanExecute = nameof(CanDone))]
    private void Done()
    {
        if (State != FlowState.Done) return;
        Reset();
        _sound.Play(SoundEvent.Tock);
    }

    private bool CanOpenReview(string? cardKey) =>
        State == FlowState.Results && Review is not null &&
        (cardKey is null || Review.CategoriesForCard(cardKey).Any());

    [RelayCommand(CanExecute = nameof(CanOpenReview))]
    private void OpenReview(string? cardKey)
    {
        if (!CanOpenReview(cardKey)) return;
        if (cardKey is not null) Review!.SelectCardCategory(cardKey);
        State = FlowState.Review;
        _sound.Play(SoundEvent.Tock);
    }

    /// <summary>The single big round button: does whatever its label says.</summary>
    [RelayCommand]
    private async Task PrimaryAsync()
    {
        switch (State)
        {
            case FlowState.Idle:
            case FlowState.Error: await ScanAsync(); break;
            case FlowState.Scanning:
            case FlowState.Running: Stop(); break;
            case FlowState.Results:
            case FlowState.Review: await RunAsync(); break;
            case FlowState.Done: Done(); break;
        }
    }

    // ---------------- helpers ----------------

    /// <summary><paramref name="result"/> without the cards and review categories of the parts <paramref name="scope"/>
    /// leaves out.</summary>
    public static ModuleScanResult Within(ModuleScanResult result, ScanScope scope) => scope.IsEverything
        ? result
        : result with
        {
            Cards = result.Cards.Where(c => scope.Includes(c.Key)).ToList(),
            Categories = result.Categories.Where(c => scope.Includes(c.CardKey)).ToList(),
        };

    private void Reset()
    {
        _generation++;
        Cards.Clear();
        DoneStats.Clear();
        Review = null;
        _categories = [];
        Progress = 0;
        Ticker = "";
        ErrorMessage = "";
        State = FlowState.Idle;
    }

    private void Fail(Exception e)
    {
        // A change the helper takes only from an administrator (machine-wide junk, maintenance, tweaks) offers to
        // restart as administrator on this page instead of stopping at a bare error.
        ErrorMessage = HelperNoticeViewModel.Fail(_helper, e, Module.Id);
        Ticker = "";
        State = FlowState.Error;
        _sound.Play(SoundEvent.Error);
    }

    private void ShowResults(ModuleScanResult result)
    {
        LastResult = result;
        ResultTitle = result.Title;
        ResultSub = result.Sub;
        _categories = result.Categories;
        Cards.Clear();
        foreach (var c in result.Cards) Cards.Add(new ResultCardViewModel(c));
        if (result.Categories.Count > 0)
        {
            var review = new ReviewViewModel(Module.Name, result.Categories, Module.RunLabel, _clock.Now)
            {
                FooterOverride = NeedsHelper ? _helper!.ActionLabel : null,
                RunHandler = () => RunAsync(),
                BackHandler = Back,
            };
            review.SelectionChanged += (_, _) => SyncCardsToSelection();
            Review = review;
            SyncCardsToSelection();
        }
        Progress = 1;
        Ticker = "";
        State = FlowState.Results;
    }

    /// <summary>Cards with review items show the selected amount (bytes or count).</summary>
    private void SyncCardsToSelection()
    {
        if (Review is null) return;
        foreach (var card in Cards)
        {
            var cats = Review.CategoriesForCard(card.Key).ToList();
            if (cats.Count == 0 || card.Model.Value is null) continue;
            card.Value = card.IsBytes ? cats.Sum(c => c.SelectedBytes) : cats.Sum(c => c.SelectedCount);
        }
        RunCommand.NotifyCanExecuteChanged();
        PrimaryCommand.NotifyCanExecuteChanged();
    }

    private void MaybeTick()
    {
        if (!PlayScanTicks) return;
        var now = _millis();
        if (_lastTick is { } last && now - last < 125) return; // at most 8 per second
        _lastTick = now;
        _sound.Play(SoundEvent.Tick);
    }
}
