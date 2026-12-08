using CommunityToolkit.Mvvm.ComponentModel;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>
/// What every My Tools panel (CPU Parker, DNS, System Repair…) shares: the services, a message line, a busy flag, and the
/// helper path for failures. A panel is opened inside the My Tools page (<see cref="ToolsViewModel.OpenTool"/>), which
/// calls <see cref="OpenedAsync"/> each time it opens and <see cref="Closed"/> when it closes (live refreshes stop).
/// </summary>
public abstract partial class ToolPanelViewModel : ObservableObject
{
    private protected ToolPanelViewModel(ToolsViewModel owner, string id)
    {
        Owner = owner;
        Id = id;
    }

    /// <summary>The tool's card id ("cpu-parker", "dns"…).</summary>
    public string Id { get; }

    internal ToolsViewModel Owner { get; }
    private protected ModuleContext Context => Owner.ToolContext;
    private protected ISystemToolsService Tools => Context.Services.Tools;
    private protected ISoundService Sound => Context.Sound;

    /// <summary>The last result or failure, in a plain sentence (the page shows it as a toast or the error bar).</summary>
    [ObservableProperty] public partial string? Message { get; set; }

    /// <summary>Something is loading or running; the panel's action buttons are off.</summary>
    [ObservableProperty] public partial bool IsBusy { get; set; }

    partial void OnIsBusyChanged(bool value) => BusyChanged();

    /// <summary>Commands whose CanExecute reads <see cref="IsBusy"/> re-check here.</summary>
    private protected virtual void BusyChanged() { }

    /// <summary>The panel opened (again): read the current state.</summary>
    internal virtual Task OpenedAsync() => Task.CompletedTask;

    /// <summary>The panel closed: stop anything live.</summary>
    internal virtual void Closed() { }

    /// <summary>False (and the helper sheet opens) while the helper is missing and changes would only be pretend.</summary>
    private protected async Task<bool> HelperReadyAsync()
    {
        if (Context.Helper?.BlocksActions != true) return true;
        await Context.Helper.RequestAsync();
        return false;
    }

    /// <summary>Shows a failure: the helper or elevation sheet when that is what it needs, else a plain sentence.</summary>
    private protected void Fail(Exception e)
    {
        Message = HelperNoticeViewModel.Fail(Context.Helper, e, ModuleId.Tools);
        Sound.Play(SoundEvent.Error);
    }

    /// <summary>Sets <see cref="Message"/> even when the same sentence is shown again (the page reacts to changes).</summary>
    private protected void Say(string? text)
    {
        Message = null;
        Message = text;
    }
}
