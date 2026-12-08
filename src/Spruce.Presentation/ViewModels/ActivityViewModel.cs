using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.Presentation.ViewModels;

/// <summary>
/// My Activity (brief 2, a bottom utility in the sidebar; no scan flow): what Clean My Windows suggests next (the
/// recommendations that used to sit in the sidebar's Recommendations row), the cleanups still in the 7-day hold (put
/// them back), and everything it changed (the undo history Settings › Undo history shows: the same entries and undo
/// commands, from <see cref="SettingsViewModel"/>).
/// </summary>
public sealed partial class ActivityViewModel : ModuleViewModelBase
{
    private readonly SettingsViewModel _settings;

    public ActivityViewModel(ModuleContext context, SettingsViewModel settings, ObservableCollection<Recommendation> recommendations)
        : base(ModuleId.Activity, context, withFlow: false)
    {
        _settings = settings;
        Recommendations = recommendations;
        Recommendations.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRecommendations));
        _settings.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(SettingsViewModel.HasHistory): OnPropertyChanged(nameof(HasHistory)); break;
                case nameof(SettingsViewModel.IsLoading): OnPropertyChanged(nameof(IsHistoryLoading)); break;
                case nameof(SettingsViewModel.Message): Message = _settings.Message; break;
            }
        };
    }

    public string Title => Descriptor.Title;
    public string Sub => Descriptor.Sub;

    /// <summary>Up to five suggestions (the shell's list, refreshed after each run).</summary>
    public ObservableCollection<Recommendation> Recommendations { get; }
    public bool HasRecommendations => Recommendations.Count > 0;

    /// <summary>The undo history, newest first (shared with Settings › Undo history).</summary>
    public ObservableCollection<HistoryEntryViewModel> History => _settings.History;
    public bool HasHistory => _settings.HasHistory;
    public bool IsHistoryLoading => _settings.IsLoading;

    /// <summary>Cleanups still in the 7-day holding folder.</summary>
    public ObservableCollection<HeldCleanup> Held { get; } = [];
    public bool HasHeld => Held.Count > 0;

    /// <summary>The last result or failure (undo, put back), for the page's toast or error bar.</summary>
    [ObservableProperty] public partial string? Message { get; set; }

    protected override Task OnFirstActivateAsync() => RefreshAsync();

    /// <summary>Reads the history and the held cleanups again (the page calls it each time it is shown).</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        await _settings.LoadAsync();
        try
        {
            var held = await Context.Services.Clean.GetHeldAsync(CancellationToken.None);
            Held.Clear();
            foreach (var h in held.OrderByDescending(h => h.CleanedAt)) Held.Add(h);
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
        OnPropertyChanged(nameof(HasHeld));
    }

    [RelayCommand]
    private void OpenRecommendation(Recommendation? r)
    {
        if (r is not null) Context.Navigation.GoTo(r.Target, r.Sub);
    }

    /// <summary>Puts a held cleanup back where it was.</summary>
    [RelayCommand]
    private async Task PutBackAsync(HeldCleanup? held)
    {
        if (held is null) return;
        try
        {
            await Context.Services.Clean.RestoreAsync(held.Id, CancellationToken.None);
            Held.Remove(held);
            Message = UserMessages.Success(L.Plural("CleanupPutBack", held.ItemCount, Format.Bytes(held.Bytes)));
            Sound.Play(SoundEvent.Done);
        }
        catch (Exception e)
        {
            Message = UserMessages.Error(e);
            Sound.Play(SoundEvent.Error);
        }
        OnPropertyChanged(nameof(HasHeld));
    }
}
