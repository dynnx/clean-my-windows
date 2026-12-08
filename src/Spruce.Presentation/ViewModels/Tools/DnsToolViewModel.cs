using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>One DNS choice: a provider, its name and a short line about it.</summary>
public sealed record DnsChoice(DnsProvider Provider, string Name, string Detail);

/// <summary>
/// DNS and network: each active adapter's DNS servers, a choice of Cloudflare, Google, Quad9 or Automatic (the
/// addresses are fixed in the helper; the app only names the provider), Flush DNS, and Reset network stack (asks
/// first; Windows needs a restart afterwards).
/// </summary>
public sealed partial class DnsToolViewModel : ToolPanelViewModel
{
    internal DnsToolViewModel(ToolsViewModel owner) : base(owner, ToolIds.Dns)
    {
        Choices =
        [
            new(DnsProvider.Automatic, L.T("ToolDnsAutomatic"), L.T("ToolDnsAutomaticDesc")),
            new(DnsProvider.Cloudflare, L.T("ToolDnsCloudflare"), L.T("ToolDnsCloudflareDesc")),
            new(DnsProvider.Google, L.T("ToolDnsGoogle"), L.T("ToolDnsGoogleDesc")),
            new(DnsProvider.Quad9, L.T("ToolDnsQuad9"), L.T("ToolDnsQuad9Desc")),
        ];
    }

    public IReadOnlyList<DnsChoice> Choices { get; }

    public ObservableCollection<AdapterDns> Adapters { get; } = [];

    /// <summary>The choice the user picked (starts at what the adapters use when they all agree).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial DnsProvider? Selected { get; set; }

    [ObservableProperty] public partial bool IsResetConfirmOpen { get; set; }

    /// <summary>A reset or DNS change asked for a restart.</summary>
    [ObservableProperty] public partial bool RestartNeeded { get; set; }

    /// <summary>What every adapter uses now, when they all agree (null: mixed, custom, or none).</summary>
    public DnsProvider? Current
    {
        get
        {
            if (Adapters.Count == 0) return null;
            var first = Provider(Adapters[0]);
            return Adapters.All(a => Provider(a) == first) ? first : null;
        }
    }

    private static DnsProvider? Provider(AdapterDns a) => a.IsAutomatic ? DnsProvider.Automatic : a.Provider;

    public string ServersText(AdapterDns a) => a.IsAutomatic
        ? L.T("ToolDnsAdapterAuto") + (a.Servers.Count > 0 ? " · " + string.Join(", ", a.Servers) : "")
        : a.Servers.Count == 0 ? L.T("ToolDnsNoServers") : string.Join(", ", a.Servers);

    public string? ProviderName(AdapterDns a) => Provider(a) is { } p ? Choices.First(c => c.Provider == p).Name : null;

    internal override Task OpenedAsync() => LoadAsync();

    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var list = await Tools.GetDnsAsync(CancellationToken.None);
            Adapters.Clear();
            foreach (var a in list) Adapters.Add(a);
            Selected ??= Current;
            OnPropertyChanged(nameof(Current));
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void Choose(DnsChoice? choice)
    {
        if (choice is null || Selected == choice.Provider) return;
        Selected = choice.Provider;
        Sound.Play(SoundEvent.Select);
    }

    private bool CanApply() => Selected is not null && !IsBusy;

    /// <summary>Sets every active adapter to the picked provider (recorded for undo).</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (Selected is not { } provider) return;
        if (!await HelperReadyAsync()) return;
        IsBusy = true;
        try
        {
            var r = await Tools.SetDnsAsync(provider, CancellationToken.None);
            RestartNeeded |= r.RestartNeeded;
            var name = Choices.First(c => c.Provider == provider).Name;
            if (r.Failed == 0)
            {
                Say(UserMessages.Success(L.T("ToolDnsSet", name)));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                Say(UserMessages.Failure(r.Message ?? L.T("ToolDnsSome", r.Succeeded, r.Failed)));
                Sound.Play(SoundEvent.Error);
            }
            var list = await Tools.GetDnsAsync(CancellationToken.None);
            Adapters.Clear();
            foreach (var a in list) Adapters.Add(a);
            OnPropertyChanged(nameof(Current));
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private Task FlushAsync() => RunAsync(RepairKind.FlushDns);

    /// <summary>Asks first: the reset drops every connection and Windows needs a restart.</summary>
    [RelayCommand]
    private void ResetNetwork()
    {
        if (IsBusy) return;
        IsResetConfirmOpen = true;
        Sound.Play(SoundEvent.Open);
    }

    [RelayCommand]
    private async Task ConfirmResetAsync()
    {
        IsResetConfirmOpen = false;
        await RunAsync(RepairKind.ResetNetwork);
    }

    [RelayCommand]
    private void CancelReset()
    {
        IsResetConfirmOpen = false;
        Sound.Play(SoundEvent.Close);
    }

    private async Task RunAsync(RepairKind kind)
    {
        if (IsBusy) return;
        if (!await HelperReadyAsync()) return;
        IsBusy = true;
        var lastError = (string?)null;
        try
        {
            var r = await Tools.RunRepairAsync(kind, new UiProgress<ConsoleLine>(l => { if (l.IsError) lastError = l.Text; }), CancellationToken.None);
            bool restart = r.RestartNeeded || kind == RepairKind.ResetNetwork;
            RestartNeeded |= restart;
            if (r.Failed == 0)
            {
                var done = kind == RepairKind.FlushDns ? L.T("ToolDnsFlushed") : L.T("ToolDnsResetDone");
                Say(UserMessages.Success(done + (restart ? L.T("RestartToFinish") : "")));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                Say(UserMessages.Failure(r.Message ?? lastError ?? L.T("ToolRepairFailed")));
                Sound.Play(SoundEvent.Error);
            }
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; }
    }

    private protected override void BusyChanged() => ApplyCommand.NotifyCanExecuteChanged();
}
