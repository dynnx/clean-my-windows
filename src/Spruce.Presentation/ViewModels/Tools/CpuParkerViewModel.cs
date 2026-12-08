using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>One logical processor in the CPU Parker grid (updated in place every second).</summary>
public sealed partial class CoreCellViewModel(int index) : ObservableObject
{
    public int Index { get; } = index;
    public string Label => L.T("ToolCpuCore", Index);

    /// <summary>Null: Windows didn't say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial bool? Parked { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadText))]
    public partial double LoadPercent { get; set; }

    public string LoadText => LoadPercent.ToString("0", CultureInfo.CurrentCulture) + "%";
    public string StateText => Parked switch { true => L.T("ToolCpuParked"), false => L.T("ToolCpuActive"), _ => L.T("ToolCpuUnknown") };
}

/// <summary>A power plan the CPU Parker offers, backed by a catalog tweak (so applying it is journalled and undoable).</summary>
public sealed partial class PowerPlanOption(string tweakId, string title, string description) : ObservableObject
{
    public string TweakId { get; } = tweakId;
    public string Title { get; } = title;
    public string Description { get; } = description;

    /// <summary>The tweak is in the catalog for this PC and its state could be read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool Available { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsOn { get; set; }

    /// <summary>Shown when the plan isn't available (Bitsum needs ParkControl).</summary>
    public string? UnavailableNote { get; init; }

    public string StatusText => !Available ? UnavailableNote ?? L.T("ToolCpuPlanUnavailable") : IsOn ? L.T("ToolCpuPlanInUse") : L.T("ToolCpuPlanNotInUse");
}

/// <summary>
/// CPU Parker: a live grid of every logical processor (parked or not, and its load, read again every second while the
/// panel is open and the window is on screen), the active plan's minimum and maximum cores, "Unpark all cores when
/// plugged in" (minimum 100 % on AC; the battery value is shown, not changed), a minimum-cores slider, "Undo my changes"
/// (undoes this session's changes through the undo journal), two power plans as catalog actions, and the timer: the
/// current resolution and, in Expert mode, removing a forced HPET (undoable).
/// </summary>
public sealed partial class CpuParkerViewModel : ToolPanelViewModel
{
    public const string UltimateTweak = "power.ultimate-performance";
    public const string BitsumTweak = "power.bitsum-highest-performance";
    public const string PlatformClockTweak = "gaming.platform-clock-default";

    private CancellationTokenSource? _live;
    /// <summary>Bumped by every open and close: a load that finishes after its panel closed starts nothing.</summary>
    private int _openGeneration;
    /// <summary>The undo-journal entries of the core-parking changes made since the app started, newest last.</summary>
    private readonly List<string> _sessionEntries = [];
    private TweakInfo? _platformClock;

    internal CpuParkerViewModel(ToolsViewModel owner) : base(owner, ToolIds.CpuParker)
    {
        Plans =
        [
            new(UltimateTweak, L.T("ToolCpuUltimateTitle"), L.T("ToolCpuUltimateDesc")),
            new(BitsumTweak, L.T("ToolCpuBitsumTitle"), L.T("ToolCpuBitsumDesc")) { UnavailableNote = L.T("ToolCpuBitsumNeedsParkControl") },
        ];
    }

    public ObservableCollection<CoreCellViewModel> Cores { get; } = [];
    public IReadOnlyList<PowerPlanOption> Plans { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoresText))]
    public partial int MinCoresPercent { get; set; } = 100;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoresText))]
    public partial int MaxCoresPercent { get; set; } = 100;

    /// <summary>CPMINCORES on battery (null: not read). Shown only; CPU Parker changes the plugged-in value.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoresText))]
    public partial int? MinCoresOnBatteryPercent { get; set; }

    /// <summary>The plan has core parking settings.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UnparkAllCommand), nameof(ApplyMinimumCommand))]
    public partial bool Supported { get; set; } = true;

    [ObservableProperty] public partial string? Note { get; set; }

    /// <summary>The slider: minimum cores kept unparked, 0..100 %.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SliderText))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMinimumCommand))]
    public partial int SliderValue { get; set; } = 100;

    [ObservableProperty] public partial bool IsLoaded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimerText), nameof(CanFixTimer), nameof(TimerFixNote))]
    public partial TimerStatus? Timer { get; set; }

    /// <summary>Second confirmation before removing the forced platform clock.</summary>
    [ObservableProperty] public partial bool IsTimerConfirmOpen { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(WindowsDefaultCommand))]
    public partial bool HasSessionChange { get; set; }

    public string CoresText => MinCoresOnBatteryPercent is { } dc
        ? L.T("ToolCpuMinMaxBattery", MinCoresPercent, MaxCoresPercent, dc)
        : L.T("ToolCpuMinMax", MinCoresPercent, MaxCoresPercent);
    public string SliderText => L.T("ToolCpuSliderValue", SliderValue);
    public string ParkedText
    {
        get
        {
            int parked = Cores.Count(c => c.Parked == true);
            return Cores.Count == 0 ? "" : L.T("ToolCpuParkedCount", parked, Cores.Count);
        }
    }

    public string TimerText => Timer is not { } t ? L.T("ToolCpuTimerReading")
        : L.T("ToolCpuTimer", Ms(t.CurrentMs), Ms(t.FinestMs), Ms(t.CoarsestMs))
          + " " + (t.PlatformClockForced switch { true => L.T("ToolCpuHpetForced"), false => L.T("ToolCpuHpetDefault"), _ => L.T("ToolCpuHpetUnknown") });

    /// <summary>The forced platform clock (HPET) is set and the catalog has the tweak that removes it.</summary>
    public bool CanFixTimer => Timer?.PlatformClockForced == true && _platformClock is { Known: true };

    public string? TimerFixNote => Timer?.PlatformClockForced != true ? null
        : !Owner.ExpertMode ? L.T("ToolCpuHpetExpert")
        : _platformClock is null ? L.T("ToolCpuHpetNoTweak")
        : null;

    private static string Ms(double ms) => ms.ToString("0.###", CultureInfo.CurrentCulture);

    internal void NotifyExpert() => OnPropertyChanged(nameof(TimerFixNote));

    internal override async Task OpenedAsync()
    {
        int generation = ++_openGeneration;
        await LoadAsync();
        // Closed (or opened again) while it loaded: that open's live view must not start.
        if (generation != _openGeneration || Owner.OpenToolId != Id) return;
        StartLive();
    }

    internal override void Closed()
    {
        _openGeneration++;
        StopLive();
    }

    /// <summary>The live refresh is running (tests).</summary>
    internal bool IsLive => _live is not null;

    private void StopLive()
    {
        _live?.Cancel();
        _live?.Dispose();
        _live = null;
    }

    /// <summary>Reads parking, the power-plan tweaks and the timer.</summary>
    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            Apply(await Tools.GetCoreParkingAsync(CancellationToken.None));
            SliderValue = MinCoresPercent;
            await ReadTweaksAsync();
            Timer = await Tools.GetTimerStatusAsync(CancellationToken.None);
            IsLoaded = true;
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; }
    }

    /// <summary>The plans and the timer toggle are Performance-module catalog items, so they are read by id through the
    /// tools service (the Tweaks service lists only the Tweaks module). A service that can't (the demo) falls back to the
    /// Tweaks list.</summary>
    private async Task ReadTweaksAsync()
    {
        var plans = await Tools.GetPowerPlansAsync(Plans.Select(p => p.TweakId).ToList(), CancellationToken.None);
        var clock = await Tools.GetTweaksByIdAsync([PlatformClockTweak], CancellationToken.None);
        IReadOnlyList<TweakInfo>? all = null;
        if (plans is null || clock is null) all = await Context.Services.Tweaks.GetTweaksAsync(CancellationToken.None);
        foreach (var p in Plans)
        {
            if (plans is not null)
            {
                var st = plans.FirstOrDefault(x => x.TweakId == p.TweakId);
                p.Available = st is { Available: true };
                p.IsOn = st is { Available: true, IsActive: true };
            }
            else
            {
                var t = all!.FirstOrDefault(x => x.Id == p.TweakId);
                p.Available = t is { Known: true };
                p.IsOn = t is { Known: true, IsOn: true };
            }
        }
        _platformClock = (clock ?? all!).FirstOrDefault(x => x.Id == PlatformClockTweak);
        OnPropertyChanged(nameof(CanFixTimer));
        OnPropertyChanged(nameof(TimerFixNote));
    }

    private void StartLive()
    {
        Closed();
        var cts = _live = new CancellationTokenSource();
        _ = LiveAsync(cts.Token);
    }

    private async Task LiveAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Owner.Delay(TimeSpan.FromSeconds(1), ct);
                // Another page is showing, or the window is minimised or in the tray: no reads until it is back.
                if (Context.Navigation.Current != ModuleId.Tools || !Owner.IsWindowShown || Owner.OpenToolId != Id) continue;
                var snap = await Tools.GetCoreParkingAsync(ct);
                if (ct.IsCancellationRequested) return;
                Apply(snap);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                // A failed refresh stops the live view quietly (logged); the last reading stays on screen.
                UserMessages.Error(e);
                return;
            }
        }
    }

    /// <summary>Updates the grid in place (rebuilt only when the number of processors changes).</summary>
    internal void Apply(CoreParkingSnapshot s)
    {
        if (Cores.Count != s.Cores.Count || !Cores.Select(c => c.Index).SequenceEqual(s.Cores.Select(c => c.Index)))
        {
            Cores.Clear();
            foreach (var c in s.Cores) Cores.Add(new CoreCellViewModel(c.Index));
        }
        for (int i = 0; i < s.Cores.Count; i++)
        {
            Cores[i].Parked = s.Cores[i].Parked;
            Cores[i].LoadPercent = s.Cores[i].LoadPercent;
        }
        MinCoresPercent = s.MinCoresPercent;
        MaxCoresPercent = s.MaxCoresPercent;
        MinCoresOnBatteryPercent = s.MinCoresOnBatteryPercent;
        Supported = s.Supported;
        Note = s.Note ?? (s.Supported ? null : L.T("ToolCpuNotSupported"));
        OnPropertyChanged(nameof(ParkedText));
    }

    private bool CanSet() => Supported && !IsBusy;

    /// <summary>Minimum cores 100 %: no core is parked while plugged in.</summary>
    [RelayCommand(CanExecute = nameof(CanSet))]
    private Task UnparkAllAsync() => SetMinimumAsync(100);

    [RelayCommand(CanExecute = nameof(CanSet))]
    private Task ApplyMinimumAsync() => SetMinimumAsync(Math.Clamp(SliderValue, 0, 100));

    private async Task SetMinimumAsync(int percent)
    {
        if (!await HelperReadyAsync()) return;
        IsBusy = true;
        try
        {
            var r = await Tools.SetCoreParkingAsync(percent, CancellationToken.None);
            if (r.Failed > 0) { Say(UserMessages.Failure(r.Message ?? L.T("ToolCpuSetFailed"))); Sound.Play(SoundEvent.Error); }
            else if (r.Succeeded == 0)
            {
                // The plan already had this value: nothing changed and nothing was recorded.
                Say(L.T("ToolCpuSetAlready", percent));
                Sound.Play(SoundEvent.Tock);
            }
            else
            {
                if (r.HistoryEntryId is { } id) { _sessionEntries.Add(id); HasSessionChange = true; }
                Say(UserMessages.Success(L.T("ToolCpuSet", percent) + (r.RestartNeeded ? L.T("RestartToFinish") : "")));
                Sound.Play(SoundEvent.Done);
            }
            Apply(await Tools.GetCoreParkingAsync(CancellationToken.None));
            SliderValue = MinCoresPercent;
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; }
    }

    private bool CanDefault() => HasSessionChange && !IsBusy;

    /// <summary>"Undo my changes": puts back the minimum the plan had before this session's core-parking changes, by
    /// undoing them newest first. Older changes are in Settings › Undo history.</summary>
    [RelayCommand(CanExecute = nameof(CanDefault))]
    private async Task WindowsDefaultAsync()
    {
        if (!await HelperReadyAsync()) return;
        IsBusy = true;
        try
        {
            for (int i = _sessionEntries.Count - 1; i >= 0; i--)
            {
                await Context.Services.History.UndoAsync(_sessionEntries[i], CancellationToken.None);
                _sessionEntries.RemoveAt(i);
            }
            HasSessionChange = false;
            Apply(await Tools.GetCoreParkingAsync(CancellationToken.None));
            SliderValue = MinCoresPercent;
            Say(UserMessages.Success(L.T("ToolCpuDefaultBack", MinCoresPercent)));
            Sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { Fail(e); }
        finally
        {
            HasSessionChange = _sessionEntries.Count > 0;
            IsBusy = false;
        }
    }

    /// <summary>Switches to a power plan (the catalog tweak creates it when needed and records the old plan for undo).</summary>
    [RelayCommand]
    private async Task UsePlanAsync(PowerPlanOption? plan)
    {
        if (plan is null || !plan.Available || plan.IsOn || IsBusy) return;
        if (!await HelperReadyAsync()) return;
        await ApplyTweakAsync(plan.TweakId, L.T("ToolCpuPlanSet", plan.Title));
    }

    /// <summary>"Remove forced HPET": Expert mode first, then a second confirmation.</summary>
    [RelayCommand]
    private void FixTimer()
    {
        if (!CanFixTimer) return;
        if (!Owner.ExpertMode) { Owner.RequestExpert(); return; }
        IsTimerConfirmOpen = true;
        Sound.Play(SoundEvent.Open);
    }

    [RelayCommand]
    private async Task ConfirmFixTimerAsync()
    {
        IsTimerConfirmOpen = false;
        if (!CanFixTimer || !Owner.ExpertMode) return;
        if (!await HelperReadyAsync()) return;
        await ApplyTweakAsync(PlatformClockTweak, L.T("ToolCpuHpetRemoved"));
        try { Timer = await Tools.GetTimerStatusAsync(CancellationToken.None); }
        catch (Exception e) { UserMessages.Error(e); }
    }

    [RelayCommand]
    private void CancelFixTimer()
    {
        IsTimerConfirmOpen = false;
        Sound.Play(SoundEvent.Close);
    }

    private async Task ApplyTweakAsync(string id, string success)
    {
        IsBusy = true;
        try
        {
            var r = await Context.Services.Tweaks.ApplyAsync([new TweakChange(id, true)], null, CancellationToken.None);
            if (r.Failed == 0 && r.Applied > 0)
            {
                Say(UserMessages.Success(success + (r.RestartNeeded ? L.T("RestartToFinish") : "")));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                var outside = r.SetOutside ?? [];
                Say(UserMessages.Failure(outside.Count > 0 ? UserMessages.SetOutside(outside) : L.T("ToolsTweakFailed")));
                Sound.Play(SoundEvent.Error);
            }
            await ReadTweaksAsync();
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; }
    }

    private protected override void BusyChanged()
    {
        UnparkAllCommand.NotifyCanExecuteChanged();
        ApplyMinimumCommand.NotifyCanExecuteChanged();
        WindowsDefaultCommand.NotifyCanExecuteChanged();
    }
}
