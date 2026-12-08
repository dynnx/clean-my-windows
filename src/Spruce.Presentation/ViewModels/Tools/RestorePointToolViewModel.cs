using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>Restore point: makes one now (or says a recent one was reused, as Windows allows one a day by default).</summary>
public sealed partial class RestorePointToolViewModel : ToolPanelViewModel
{
    internal RestorePointToolViewModel(ToolsViewModel owner) : base(owner, ToolIds.RestorePoint) { }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultText))]
    public partial ToolRestorePointResult? Result { get; set; }

    public string ResultText => Result switch
    {
        null => L.T("ToolRestoreNone"),
        { Created: true, LastCreated: { } when } => L.T("ToolRestoreCreated", Format.Ago(when, Context.Clock.Now)),
        { Created: true } => L.T("ToolRestoreCreatedNow"),
        { ReusedRecent: true, LastCreated: { } when } => L.T("ToolRestoreReused", Format.Ago(when, Context.Clock.Now)),
        { ReusedRecent: true } => L.T("ToolRestoreReusedNoDate"),
        _ => Result.Message ?? L.T("ToolRestoreNotMade"),
    };

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (IsBusy) return;
        if (!await HelperReadyAsync()) return;
        IsBusy = true;
        Sound.Play(SoundEvent.Tock);
        try
        {
            Result = await Tools.CreateRestorePointAsync(CancellationToken.None);
            if (Result.Created || Result.ReusedRecent)
            {
                Say(UserMessages.Success(ResultText));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                Say(UserMessages.Failure(ResultText));
                Sound.Play(SoundEvent.Error);
            }
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; }
    }
}
