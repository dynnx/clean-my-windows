using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>A debloat preset: a fixed set of existing catalog tweak ids, each turned on.</summary>
public sealed record DebloatPreset(string Id, string Name, string Description, string IconKey, IReadOnlyList<string> TweakIds);

/// <summary>The presets. Only ids that exist in catalog/tweaks (a test checks every one), none of them Expert.</summary>
public static class DebloatPresets
{
    public static readonly IReadOnlyList<string> Classic =
    [
        "context.classic-menu",
        "taskbar.align-left",
        "taskbar.hide-widgets-button",
        "taskbar.hide-chat",
        "taskbar.hide-task-view",
        "taskbar.end-task",
        "start.bing-search-off",
        "start.web-suggestions-off",
        "start.more-pins",
    ];

    public static readonly IReadOnlyList<string> Quiet =
    [
        "privacy.suggested-content",
        "privacy.consumer-features",
        "privacy.advertising-id",
        "privacy.setup-reminders",
        "privacy.settings-suggestions-off",
        "privacy.settings-online-tips-off",
        "privacy.lock-screen-tips-off",
        "privacy.spotlight-off",
        "start.tips-recommendations-off",
        "start.account-notifications-off",
        "start.personalized-sites-off",
        "taskbar.search-highlights-off",
    ];

    /// <summary>The presets with their names in the current language.</summary>
    public static IReadOnlyList<DebloatPreset> Create() =>
    [
        new("classic", L.T("ToolDebloatClassic"), L.T("ToolDebloatClassicDesc"), "taskbar", Classic),
        new("quiet", L.T("ToolDebloatQuiet"), L.T("ToolDebloatQuietDesc"), "bell", Quiet),
    ];
}

/// <summary>Where one preset item stands on this PC.</summary>
public enum DebloatItemState { AlreadyOn, WillChange, Unavailable, Changed, Failed }

/// <summary>One setting of the picked preset, with its current state.</summary>
public sealed partial class DebloatItemViewModel(string id) : ObservableObject
{
    public string Id { get; } = id;

    [ObservableProperty] public partial string Name { get; set; } = id;
    [ObservableProperty] public partial string? Description { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial DebloatItemState State { get; set; }

    public string StateText => State switch
    {
        DebloatItemState.AlreadyOn => L.T("ToolDebloatAlreadyOn"),
        DebloatItemState.WillChange => L.T("ToolDebloatWillChange"),
        DebloatItemState.Changed => L.T("ToolDebloatChanged"),
        DebloatItemState.Failed => L.T("ToolDebloatFailed"),
        _ => L.T("ToolDebloatUnavailable"),
    };
}

/// <summary>
/// Windows 11 layout and debloat: pick a preset, every setting in it is read first (its current state shown), and
/// Apply turns on only the ones that are off, in one run through the Tweaks service, which journals it as one undoable
/// change and makes a restore point first.
/// </summary>
public sealed partial class DebloatViewModel : ToolPanelViewModel
{
    internal DebloatViewModel(ToolsViewModel owner) : base(owner, ToolIds.Debloat) => Presets = DebloatPresets.Create();

    public IReadOnlyList<DebloatPreset> Presets { get; }

    [ObservableProperty] public partial DebloatPreset? SelectedPreset { get; set; }

    public ObservableCollection<DebloatItemViewModel> Items { get; } = [];

    public int ToChangeCount => Items.Count(i => i.State == DebloatItemState.WillChange);
    public string SummaryText => SelectedPreset is null ? L.T("ToolDebloatPick")
        : IsBusy && Items.Count == 0 ? L.T("ToolDebloatReading")
        : ToChangeCount == 0 ? L.T("ToolDebloatNothing")
        : L.Plural("ToolDebloatToChange", ToChangeCount, Items.Count);

    [ObservableProperty] public partial bool RestartNeeded { get; set; }

    internal override Task OpenedAsync() => SelectedPreset is { } p ? DetectAsync(p) : SelectAsync(Presets[0]);

    [RelayCommand]
    private Task SelectAsync(DebloatPreset? preset)
    {
        if (preset is null) return Task.CompletedTask;
        if (SelectedPreset != preset) Sound.Play(SoundEvent.Select);
        return DetectAsync(preset);
    }

    /// <summary>Reads every setting in <paramref name="preset"/> (the same read as the Tweaks scan).</summary>
    public async Task DetectAsync(DebloatPreset preset)
    {
        SelectedPreset = preset;
        IsBusy = true;
        Items.Clear();
        Notify();
        try
        {
            // Exactly the preset's ids, whatever module they belong to (Quiet is mostly Protection items, which the
            // Tweaks service's list leaves out). A service that can't read by id (the demo) falls back to that list.
            var found = await Tools.GetTweaksByIdAsync(preset.TweakIds, CancellationToken.None)
                ?? await Context.Services.Tweaks.DetectAsync(null, CancellationToken.None);
            var all = found.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
            if (SelectedPreset != preset) return;
            foreach (var id in preset.TweakIds)
            {
                var item = new DebloatItemViewModel(id);
                if (all.TryGetValue(id, out var t))
                {
                    item.Name = t.Name;
                    item.Description = t.Description;
                    // Never an Expert item; a setting that couldn't be read is left alone.
                    item.State = !t.Known || t.Risk == Risk.Expert ? DebloatItemState.Unavailable
                        : t.IsOn ? DebloatItemState.AlreadyOn : DebloatItemState.WillChange;
                }
                else item.State = DebloatItemState.Unavailable;
                Items.Add(item);
            }
        }
        catch (Exception e) { Fail(e); }
        finally
        {
            IsBusy = false;
            Notify();
        }
    }

    private bool CanApply() => !IsBusy && ToChangeCount > 0;

    /// <summary>Turns on the settings that are off, in one undoable run.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var todo = Items.Where(i => i.State == DebloatItemState.WillChange).ToList();
        if (todo.Count == 0) return;
        if (!await HelperReadyAsync()) return;
        IsBusy = true;
        Sound.Play(SoundEvent.Sweep);
        try
        {
            var r = await Context.Services.Tweaks.ApplyAsync(todo.Select(i => new TweakChange(i.Id, true)).ToList(), null, CancellationToken.None);
            var failed = r.FailedIds.ToHashSet();
            foreach (var i in todo) i.State = failed.Contains(i.Id) ? DebloatItemState.Failed : DebloatItemState.Changed;
            RestartNeeded |= r.RestartNeeded;
            var outside = r.SetOutside ?? [];
            if (r.Failed == 0)
            {
                Say(UserMessages.Success(L.Plural("ToolDebloatApplied", r.Applied) + (r.RestartNeeded ? L.T("RestartToFinish") : "")));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                Say(UserMessages.Failure(L.T("ToolDebloatSome", r.Applied, r.Failed) + (outside.Count > 0 ? " " + UserMessages.SetOutside(outside) : "")));
                Sound.Play(SoundEvent.Error);
            }
        }
        catch (Exception e) { Fail(e); }
        finally
        {
            IsBusy = false;
            Notify();
        }
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(ToChangeCount));
        OnPropertyChanged(nameof(SummaryText));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private protected override void BusyChanged() => Notify();
}
