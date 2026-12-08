using System.Collections.ObjectModel;
using System.Net;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>
/// What a hosts entry may contain: the same rules as Spruce.Core's HostsFile.Validate, which the helper applies before it
/// writes the file. The editor checks them as you type so Save never sends something the helper would refuse.
/// </summary>
public static class HostsRules
{
    /// <summary>The most entries the helper writes.</summary>
    public const int MaxEntries = 2000;
    public const int MaxHostLength = 253;
    public const int MaxCommentLength = 200;

    /// <summary>Null when <paramref name="address"/> is an IPv4 dotted quad or an IPv6 literal (no scope id, no brackets),
    /// else why not.</summary>
    public static string? CheckAddress(string? address)
    {
        var a = address?.Trim() ?? "";
        if (a.Length == 0) return L.T("ToolHostsNeedAddress");
        return IsValidAddress(a) ? null : L.T("ToolHostsBadAddress");
    }

    private static bool IsValidAddress(string s)
    {
        if (s.Length > 45) return false;
        foreach (var ch in s)
            if (!(char.IsAsciiHexDigit(ch) || ch is '.' or ':')) return false;
        if (!IPAddress.TryParse(s, out var ip)) return false;
        return ip.AddressFamily switch
        {
            AddressFamily.InterNetwork => s.Split('.') is { Length: 4 } parts && parts.All(p => p.Length is > 0 and <= 3 && p.All(char.IsAsciiDigit)),
            AddressFamily.InterNetworkV6 => s.Contains(':'),
            _ => false,
        };
    }

    /// <summary>Null when <paramref name="host"/> is an RFC 1123 host name (dot-separated labels of 1 to 63 letters, digits
    /// and hyphens, none starting or ending with a hyphen, at most 253 in all), else why not.</summary>
    public static string? CheckHost(string? host)
    {
        var h = host?.Trim() ?? "";
        if (h.Length == 0) return L.T("ToolHostsNeedHost");
        if (h.Length > MaxHostLength) return L.T("ToolHostsBadHost");
        foreach (var label in h.Split('.'))
        {
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-') return L.T("ToolHostsBadHost");
            foreach (var ch in label)
                if (!(char.IsAsciiLetterOrDigit(ch) || ch == '-')) return L.T("ToolHostsBadHost");
        }
        return null;
    }

    /// <summary>A note is one line of at most <see cref="MaxCommentLength"/> characters.</summary>
    public static string? CheckComment(string? comment) =>
        comment is null ? null
        : comment.Length > MaxCommentLength || comment.Any(ch => char.IsControl(ch) || ch is '\u2028' or '\u2029' or '\u0085') ? L.T("ToolHostsBadComment")
        : null;
}

/// <summary>One editable line of the hosts file.</summary>
public sealed partial class HostsEntryViewModel : ObservableObject
{
    private readonly HostsToolViewModel _owner;

    internal HostsEntryViewModel(HostsToolViewModel owner, HostsEntry model)
    {
        _owner = owner;
        Original = model;
        Address = model.Address;
        Host = model.Host;
        Enabled = model.Enabled;
        Comment = model.Comment;
    }

    /// <summary>The line as it was read (null: added in the editor).</summary>
    internal HostsEntry? Original { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddressError), nameof(HasError))]
    public partial string Address { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HostError), nameof(HasError))]
    public partial string Host { get; set; }

    [ObservableProperty] public partial bool Enabled { get; set; }

    public string? Comment { get; }

    public string? AddressError => HostsRules.CheckAddress(Address);
    public string? HostError => HostsRules.CheckHost(Host);
    public bool HasError => AddressError is not null || HostError is not null || HostsRules.CheckComment(Comment) is not null;

    partial void OnAddressChanged(string value) => _owner.OnEntryChanged();
    partial void OnHostChanged(string value) => _owner.OnEntryChanged();

    partial void OnEnabledChanged(bool value)
    {
        _owner.OnEntryChanged();
        _owner.PlayToggle();
    }

    internal HostsEntry ToEntry() => new(Address.Trim(), Host.Trim(), Enabled, Comment);
}

/// <summary>
/// Hosts file editor: the file's entries (address, host, on/off), add, remove and switch entries with the helper's rules
/// checked as you type, Save (asks first; the helper keeps a copy of the old file and the change can be undone) and
/// Revert (back to what was read).
/// </summary>
public sealed partial class HostsToolViewModel : ToolPanelViewModel
{
    private List<HostsEntry> _read = [];
    private bool _loading;

    internal HostsToolViewModel(ToolsViewModel owner) : base(owner, ToolIds.Hosts) { }

    public ObservableCollection<HostsEntryViewModel> Entries { get; } = [];

    [ObservableProperty] public partial string NewAddress { get; set; } = "0.0.0.0";
    [ObservableProperty] public partial string NewHost { get; set; } = "";

    [ObservableProperty] public partial bool IsSaveConfirmOpen { get; set; }

    /// <summary>The editor differs from what was read.</summary>
    public bool IsDirty
    {
        get
        {
            if (Entries.Count != _read.Count) return true;
            for (int i = 0; i < Entries.Count; i++) if (Entries[i].ToEntry() != Normal(_read[i])) return true;
            return false;
        }
    }

    public int ErrorCount => Entries.Count(e => e.HasError);
    public string? NewAddressError => NewHost.Length == 0 && NewAddress.Trim() == "0.0.0.0" ? null : HostsRules.CheckAddress(NewAddress);
    public string? NewHostError => NewHost.Trim().Length == 0 ? null : HostsRules.CheckHost(NewHost);

    public string SummaryText => ErrorCount > 0 ? L.Plural("ToolHostsErrors", ErrorCount)
        : IsDirty ? L.T("ToolHostsUnsaved")
        : L.Plural("ToolHostsCount", Entries.Count);

    private static HostsEntry Normal(HostsEntry e) => e with { Address = e.Address.Trim(), Host = e.Host.Trim() };

    internal override Task OpenedAsync() => IsDirty ? Task.CompletedTask : LoadAsync();

    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            _read = (await Tools.GetHostsAsync(CancellationToken.None)).ToList();
            Fill();
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; Notify(); }
    }

    private void Fill()
    {
        _loading = true;
        Entries.Clear();
        foreach (var e in _read) Entries.Add(new HostsEntryViewModel(this, e));
        _loading = false;
        Notify();
    }

    partial void OnNewAddressChanged(string value) => Notify();
    partial void OnNewHostChanged(string value) => Notify();

    private bool CanAdd() => !IsBusy && NewHost.Trim().Length > 0 && HostsRules.CheckAddress(NewAddress) is null
        && HostsRules.CheckHost(NewHost) is null && Entries.Count < HostsRules.MaxEntries;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        var entry = new HostsEntryViewModel(this, new HostsEntry(NewAddress.Trim(), NewHost.Trim(), true)) { Original = null };
        Entries.Add(entry);
        NewHost = "";
        Sound.Play(SoundEvent.Select);
        Notify();
    }

    [RelayCommand]
    private void Remove(HostsEntryViewModel? entry)
    {
        if (entry is null || IsBusy || !Entries.Remove(entry)) return;
        Sound.Play(SoundEvent.Poof);
        Notify();
    }

    private bool CanSave() => !IsBusy && IsDirty && ErrorCount == 0;

    /// <summary>Asks first.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        IsSaveConfirmOpen = true;
        Sound.Play(SoundEvent.Open);
    }

    [RelayCommand]
    private void CancelSave()
    {
        IsSaveConfirmOpen = false;
        Sound.Play(SoundEvent.Close);
    }

    [RelayCommand]
    private async Task ConfirmSaveAsync()
    {
        IsSaveConfirmOpen = false;
        if (!CanSave()) return;
        if (!await HelperReadyAsync()) return;
        IsBusy = true;
        try
        {
            var entries = Entries.Select(e => e.ToEntry()).ToList();
            var r = await Tools.SaveHostsAsync(entries, CancellationToken.None);
            if (r.Failed == 0)
            {
                _read = entries;
                Say(UserMessages.Success(L.T("ToolHostsSaved")));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                Say(UserMessages.Failure(r.Message ?? L.T("ToolHostsSaveFailed")));
                Sound.Play(SoundEvent.Error);
            }
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; Notify(); }
    }

    private bool CanRevert() => !IsBusy && IsDirty;

    /// <summary>Back to the file as it was read.</summary>
    [RelayCommand(CanExecute = nameof(CanRevert))]
    private void Revert()
    {
        Fill();
        Sound.Play(SoundEvent.Tock);
    }

    internal void OnEntryChanged()
    {
        if (!_loading) Notify();
    }

    internal void PlayToggle()
    {
        if (!_loading) Sound.Play(SoundEvent.Toggle);
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(ErrorCount));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(NewAddressError));
        OnPropertyChanged(nameof(NewHostError));
        AddCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        RevertCommand.NotifyCanExecuteChanged();
    }

    private protected override void BusyChanged() => Notify();
}
