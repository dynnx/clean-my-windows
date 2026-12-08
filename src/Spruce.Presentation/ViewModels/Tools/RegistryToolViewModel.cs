using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>The two confirmations a risky Expert tool asks for, in order.</summary>
public enum ConfirmStage { None, Warning, Final }

/// <summary>One group of registry findings (orphaned uninstall entries, broken App Paths).</summary>
public sealed record RegistryGroupViewModel(RegistryIssueKind Kind, string Name, string Detail, IReadOnlyList<Selectable<RegistryIssue>> Items);

/// <summary>
/// The safe registry cleaner (Expert mode only): it looks only for uninstall entries whose program is gone and App Paths
/// that point at missing files, lists them grouped with check boxes, and removes the ticked ones after a red warning and
/// a second confirmation. A .reg backup of every removed key is written first; the result says where.
/// </summary>
public sealed partial class RegistryToolViewModel : ToolPanelViewModel
{
    private CancellationTokenSource? _cts;

    internal RegistryToolViewModel(ToolsViewModel owner) : base(owner, ToolIds.Registry) { }

    public ObservableCollection<RegistryGroupViewModel> Groups { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    public partial bool HasScanned { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string Ticker { get; set; } = "";

    [ObservableProperty] public partial ConfirmStage Confirm { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultText))]
    public partial RegistryFixResult? Result { get; set; }

    public IEnumerable<Selectable<RegistryIssue>> AllItems => Groups.SelectMany(g => g.Items);
    public IReadOnlyList<Selectable<RegistryIssue>> SelectedItems => AllItems.Where(i => i.IsSelected).ToList();
    public int SelectedCount => AllItems.Count(i => i.IsSelected);

    public string SummaryText => !HasScanned ? L.T("ToolRegistryNotScanned")
        : !AllItems.Any() ? L.T("ToolRegistryClean")
        : L.Plural("ToolRegistryFound", AllItems.Count(), SelectedCount);

    public string? ResultText => Result is not { } r ? null
        : r.BackupPath is { } path ? L.T("ToolRegistryFixedBackup", r.Fixed, r.Failed, path)
        : L.T("ToolRegistryFixedNoBackup", r.Fixed, r.Failed);

    internal override void Closed() => _cts?.Cancel();

    private bool CanScan() => !IsBusy && Owner.ExpertMode;

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        _cts?.Dispose();
        var cts = _cts = new CancellationTokenSource();
        IsBusy = true;
        Result = null;
        Progress = 0;
        Clear();
        Sound.Play(SoundEvent.Scan);
        try
        {
            var found = await Tools.ScanRegistryAsync(new UiProgress<ScanProgress>(p =>
            {
                if (cts.IsCancellationRequested) return;
                Progress = p.Fraction;
                Ticker = Format.MiddleTrim(p.Ticker);
            }), cts.Token);
            foreach (var g in found.GroupBy(i => i.Kind).OrderBy(g => g.Key))
            {
                var items = g.Select(i => new Selectable<RegistryIssue>(i, i.DefaultSelected)).ToList();
                foreach (var i in items) i.PropertyChanged += OnItemChanged;
                Groups.Add(new RegistryGroupViewModel(g.Key, GroupName(g.Key), GroupDetail(g.Key), items));
            }
            HasScanned = true;
            Sound.Play(found.Count > 0 ? SoundEvent.Found : SoundEvent.Done);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception e) { Fail(e); }
        finally
        {
            IsBusy = false;
            Ticker = "";
            Notify();
        }
    }

    public static string GroupName(RegistryIssueKind kind) => kind == RegistryIssueKind.OrphanedUninstallEntry ? L.T("ToolRegistryOrphans") : L.T("ToolRegistryAppPaths");
    public static string GroupDetail(RegistryIssueKind kind) => kind == RegistryIssueKind.OrphanedUninstallEntry ? L.T("ToolRegistryOrphansDesc") : L.T("ToolRegistryAppPathsDesc");

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Selectable<RegistryIssue>.IsSelected)) Notify();
    }

    private void Clear()
    {
        foreach (var i in AllItems) i.PropertyChanged -= OnItemChanged;
        Groups.Clear();
        HasScanned = false;
    }

    private bool CanFix() => !IsBusy && HasScanned && SelectedCount > 0 && Owner.ExpertMode;

    /// <summary>First the red warning, then the final confirmation, then the fix.</summary>
    [RelayCommand(CanExecute = nameof(CanFix))]
    private void Fix()
    {
        Confirm = ConfirmStage.Warning;
        Sound.Play(SoundEvent.Open);
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (Confirm == ConfirmStage.Warning)
        {
            Confirm = ConfirmStage.Final;
            Sound.Play(SoundEvent.Open);
            return;
        }
        Confirm = ConfirmStage.None;
        if (!CanFix()) return;
        if (!await HelperReadyAsync()) return;
        var picked = SelectedItems;
        IsBusy = true;
        Sound.Play(SoundEvent.Sweep);
        try
        {
            var r = Result = await Tools.FixRegistryAsync(picked.Select(i => i.Model.Id).ToList(), CancellationToken.None);
            // Read again: what is listed now is what is still there.
            Clear();
            Say(r.Failed == 0 ? UserMessages.Success(ResultText!) : UserMessages.Failure(ResultText!));
            Sound.Play(r.Failed == 0 ? SoundEvent.Done : SoundEvent.Error);
        }
        catch (Exception e) { Fail(e); }
        finally
        {
            IsBusy = false;
            Notify();
        }
    }

    [RelayCommand]
    private void CancelConfirm()
    {
        Confirm = ConfirmStage.None;
        Sound.Play(SoundEvent.Close);
    }

    [RelayCommand]
    private void SelectAll()
    {
        bool all = AllItems.All(i => i.IsSelected);
        foreach (var i in AllItems) i.IsSelected = !all;
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SummaryText));
        FixCommand.NotifyCanExecuteChanged();
        ScanCommand.NotifyCanExecuteChanged();
    }

    private protected override void BusyChanged() => Notify();

    internal void NotifyExpert()
    {
        if (!Owner.ExpertMode) Confirm = ConfirmStage.None;
        Notify();
    }
}
