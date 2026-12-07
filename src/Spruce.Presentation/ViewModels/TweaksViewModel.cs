using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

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

    /// <summary>The switch. Differs from Model.IsOn while the change is pending.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending))]
    public partial bool IsOn { get; set; }

    public bool IsPending => IsOn != Model.IsOn;

    /// <summary>Expert items can be changed only in Expert mode.</summary>
    public bool CanChange => !IsExpert || _owner.ExpertMode;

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

/// <summary>
/// Tweaks: switches grouped like Windows Settings. Changes are pending until Apply.
/// Expert items stay hidden until Expert mode is on (which itself needs a confirmation),
/// and applying any Expert change needs a second confirmation.
/// </summary>
public sealed partial class TweaksViewModel : ModuleViewModelBase
{
    private List<TweakItemViewModel> _all = [];

    public TweaksViewModel(ModuleContext context) : base(ModuleId.Tweaks, context, withFlow: false)
    {
        context.Preferences.PropertyChanged += OnPreferencesChanged;
    }

    public ObservableCollection<TweakGroupViewModel> Groups { get; } = [];
    public ObservableCollection<TweakItemViewModel> PendingChanges { get; } = [];
    /// <summary>Group names for the left list / jump bar (all groups, before search).</summary>
    public ObservableCollection<string> GroupNames { get; } = [];

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    /// <summary>null = show every group.</summary>
    [ObservableProperty] public partial string? SelectedGroup { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; set; }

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
    public string PendingText => PendingCount == 0 ? "No changes" : Format.Plural(PendingCount, "change") + " to apply";
    public int HiddenExpertCount => ExpertMode ? 0 : _all.Count(t => t.IsExpert);
    public IReadOnlyList<TweakItemViewModel> AllTweaks => _all;

    partial void OnSearchTextChanged(string value) => Rebuild();
    partial void OnSelectedGroupChanged(string? value) => Rebuild();

    protected override Task OnFirstActivateAsync() => LoadAsync();

    /// <summary>Reads every tweak's real current state.</summary>
    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var list = await Context.Services.Tweaks.GetTweaksAsync(CancellationToken.None);
            _all = list.Select(t => new TweakItemViewModel(t, this)).ToList();
            PendingChanges.Clear();
            GroupNames.Clear();
            foreach (var g in _all.Select(t => t.Group).Distinct()) GroupNames.Add(g);
            Rebuild();
        }
        catch (Exception e) { Message = e.Message; }
        finally { IsLoading = false; NotifyPending(); }
    }

    internal void OnItemChanged(TweakItemViewModel item)
    {
        if (item.IsPending) { if (!PendingChanges.Contains(item)) PendingChanges.Add(item); }
        else PendingChanges.Remove(item);
        Sound.Play(SoundEvent.Toggle);
        NotifyPending();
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

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ConfirmApplyAsync()
    {
        IsApplyConfirmOpen = false;
        await ApplyNowAsync();
    }

    [RelayCommand]
    private void CancelApply() => IsApplyConfirmOpen = false;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Discard()
    {
        foreach (var t in PendingChanges.ToList()) t.Discard();
        PendingChanges.Clear();
        NotifyPending();
    }

    private async Task ApplyNowAsync()
    {
        var pending = PendingChanges.ToList();
        if (pending.Count == 0) return;
        IsApplying = true;
        Progress = 0;
        Sound.Play(SoundEvent.Sweep);
        try
        {
            var result = await Context.Services.Tweaks.ApplyAsync(
                pending.Select(t => new TweakChange(t.Id, t.IsOn)).ToList(),
                new UiProgress<double>(p => Progress = p),
                CancellationToken.None);
            var failed = result.FailedIds.ToHashSet();
            foreach (var t in pending)
            {
                if (failed.Contains(t.Id)) t.Discard(); else t.Commit();
                PendingChanges.Remove(t);
            }
            RestartNeeded |= result.RestartNeeded || pending.Any(t => !failed.Contains(t.Id) && t.RequiresRestart);
            Message = result.Failed == 0
                ? $"Applied {Format.Plural(result.Applied, "change")}." + (RestartNeeded ? " Restart to finish." : "")
                : $"Applied {result.Applied}, {result.Failed} could not be changed.";
            Sound.Play(result.Failed == 0 ? SoundEvent.Done : SoundEvent.Error);
        }
        catch (Exception e)
        {
            Message = e.Message;
            Sound.Play(SoundEvent.Error);
        }
        finally
        {
            IsApplying = false;
            Progress = 0;
            NotifyPending();
        }
    }

    // ---------- helpers ----------

    private void Rebuild()
    {
        var s = SearchText.Trim();
        Groups.Clear();
        var q = _all.Where(t => !t.IsExpert || ExpertMode);
        if (SelectedGroup is { } g) q = q.Where(t => t.Group == g);
        if (s.Length > 0) q = q.Where(t => t.Name.Contains(s, StringComparison.OrdinalIgnoreCase) || t.Description.Contains(s, StringComparison.OrdinalIgnoreCase));
        foreach (var grp in q.GroupBy(t => t.Group)) Groups.Add(new TweakGroupViewModel(grp.Key, grp.ToList()));
    }

    private void NotifyPending()
    {
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(PendingHasExpert));
        OnPropertyChanged(nameof(PendingText));
        ApplyCommand.NotifyCanExecuteChanged();
        ConfirmApplyCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
    }
}
