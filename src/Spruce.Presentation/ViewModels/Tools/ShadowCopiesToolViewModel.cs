using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>The shadow copies on one volume, newest first.</summary>
public sealed record ShadowVolumeViewModel(string Volume, IReadOnlyList<ShadowCopyInfo> Copies)
{
    public int OlderCount => Copies.Count(c => !c.IsNewest);
}

/// <summary>
/// Shadow copies (Expert mode only): every Volume Shadow Copy per volume, and "Delete all but the newest" after a red
/// warning and a second confirmation. The newest copy on each volume is always kept. This can't be undone.
/// </summary>
public sealed partial class ShadowCopiesToolViewModel : ToolPanelViewModel
{
    internal ShadowCopiesToolViewModel(ToolsViewModel owner) : base(owner, ToolIds.ShadowCopies) { }

    public ObservableCollection<ShadowVolumeViewModel> Volumes { get; } = [];

    [ObservableProperty] public partial ConfirmStage Confirm { get; set; }

    public int OlderCount => Volumes.Sum(v => v.OlderCount);
    public int TotalCount => Volumes.Sum(v => v.Copies.Count);

    public string SummaryText => TotalCount == 0 ? L.T("ToolShadowNone") : L.Plural("ToolShadowCount", TotalCount, OlderCount);

    internal override Task OpenedAsync() => LoadAsync();

    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var list = await Tools.GetShadowCopiesAsync(CancellationToken.None);
            Volumes.Clear();
            foreach (var g in list.GroupBy(c => c.Volume, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                Volumes.Add(new ShadowVolumeViewModel(g.Key, g.OrderByDescending(c => c.Created).ToList()));
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; Notify(); }
    }

    private bool CanDelete() => !IsBusy && OlderCount > 0 && Owner.ExpertMode;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void DeleteOlder()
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
        if (!CanDelete()) return;
        if (!await HelperReadyAsync()) return;
        IsBusy = true;
        Sound.Play(SoundEvent.Sweep);
        try
        {
            var r = await Tools.DeleteOlderShadowCopiesAsync(CancellationToken.None);
            if (r.Failed == 0)
            {
                Say(UserMessages.Success(L.Plural("ToolShadowDeleted", r.Succeeded)));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                Say(UserMessages.Failure(r.Message ?? L.T("ToolShadowSome", r.Succeeded, r.Failed)));
                Sound.Play(SoundEvent.Error);
            }
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; }
        await LoadAsync();
    }

    [RelayCommand]
    private void CancelConfirm()
    {
        Confirm = ConfirmStage.None;
        Sound.Play(SoundEvent.Close);
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(OlderCount));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(SummaryText));
        DeleteOlderCommand.NotifyCanExecuteChanged();
    }

    private protected override void BusyChanged() => Notify();

    internal void NotifyExpert()
    {
        if (!Owner.ExpertMode) Confirm = ConfirmStage.None;
        Notify();
    }
}
