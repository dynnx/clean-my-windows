using CommunityToolkit.Mvvm.ComponentModel;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

/// <summary>What every module view-model gets from the shell.</summary>
public sealed record ModuleContext(
    SpruceServices Services,
    PreferencesViewModel Preferences,
    INavigation Navigation,
    Func<bool> IsHoliday,
    HelperNoticeViewModel? Helper = null)
{
    public ISoundService Sound => Services.Sound;
    public IClock Clock => Services.Clock;
}

/// <summary>A tab in a module's segmented control. Key "" = the module's landing flow.</summary>
public sealed record TabItem(string Key, string Label);

public abstract partial class ModuleViewModelBase : ObservableObject
{
    private bool _activated;

    protected ModuleViewModelBase(ModuleId id, ModuleContext context, bool withFlow = true)
    {
        Descriptor = ModuleCatalog.Get(id);
        Context = context;
        if (withFlow)
            Flow = new ModuleFlowViewModel(Descriptor, context.Services.Scan, context.Sound, context.Clock, context.IsHoliday) { Helper = context.Helper, Preferences = context.Preferences };
    }

    public ModuleDescriptor Descriptor { get; }
    public ModuleId Id => Descriptor.Id;
    public string Name => Descriptor.Name;
    protected ModuleContext Context { get; }
    protected ISoundService Sound => Context.Sound;

    /// <summary>The standard scan → results → run flow, when this module has one.</summary>
    public ModuleFlowViewModel? Flow { get; private set; }

    /// <summary>For a module whose scan and run are its own (Tweaks): the standard flow over <paramref name="scan"/>.</summary>
    protected ModuleFlowViewModel UseFlow(IScanService scan) =>
        Flow = new ModuleFlowViewModel(Descriptor, scan, Context.Sound, Context.Clock, Context.IsHoliday) { Helper = Context.Helper };

    /// <summary>Tabs shown in the module's top-right segmented control. Empty = no tabs.</summary>
    public virtual IReadOnlyList<TabItem> Tabs => [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFlowTab))]
    public partial string SelectedTab { get; set; } = "";

    /// <summary>True when the landing flow (not a tool tab) is showing.</summary>
    public bool IsFlowTab => SelectedTab.Length == 0;

    partial void OnSelectedTabChanged(string value)
    {
        Sound.Play(SoundEvent.Tock);
        _ = OnTabSelectedAsync(value);
    }

    /// <summary>Loads a tab's data the first time it is shown.</summary>
    protected virtual Task OnTabSelectedAsync(string tab) => Task.CompletedTask;

    /// <summary>Called each time the module becomes visible; the first call loads data.</summary>
    public async Task ActivateAsync()
    {
        if (_activated) return;
        _activated = true;
        await OnFirstActivateAsync();
    }

    protected virtual Task OnFirstActivateAsync() => Task.CompletedTask;

    /// <summary>Navigation into a sub-view (INavigation.GoTo(module, sub)).</summary>
    public virtual void ShowSub(string? sub)
    {
        var key = sub ?? "";
        if (key.Length == 0 || Tabs.Any(t => t.Key == key)) SelectedTab = key;
    }

    /// <summary>Holiday theme switched on or off.</summary>
    public virtual void RefreshTheme() => Flow?.RefreshTheme();
}
