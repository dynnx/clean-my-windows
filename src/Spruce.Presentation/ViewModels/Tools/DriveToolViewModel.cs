using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>
/// Check &amp; optimize drive: the card's drive pill picks a local drive (<see cref="ISystemToolsService.GetDrivesAsync"/>);
/// the panel optimises it the way Windows does (TRIM on an SSD, defragment on a hard disk) with the tool's own output in
/// a live console, or marks it so Windows checks it for errors at the next restart (asked first). Optimising has no Stop:
/// the panel never says "Stopped" while the helper carries on.
/// </summary>
public sealed partial class DriveToolViewModel : ToolPanelViewModel
{
    /// <summary>The console keeps this many lines (older ones drop off the top).</summary>
    public const int MaxLines = 4000;

    private bool _loaded;

    internal DriveToolViewModel(ToolsViewModel owner) : base(owner, ToolIds.Drive) { }

    /// <summary>The local drives, as the service reports them.</summary>
    public ObservableCollection<ToolDrive> Drives { get; } = [];

    /// <summary>The drive the card's pill and the panel act on.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedLabel), nameof(StatusText))]
    [NotifyCanExecuteChangedFor(nameof(OptimizeCommand), nameof(CheckAtRestartCommand))]
    public partial ToolDrive? SelectedDrive { get; set; }

    /// <summary>"C:\" for the pill ("C:\" too before the list is read: Windows' own drive).</summary>
    public string SelectedLabel => Letter(SelectedDrive?.Letter ?? 'C');

    /// <summary>The console's lines, oldest first.</summary>
    public ObservableCollection<ConsoleLine> Lines { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(IsRunning))]
    [NotifyCanExecuteChangedFor(nameof(OptimizeCommand), nameof(CheckAtRestartCommand))]
    public partial RepairStatus Status { get; set; }

    public bool IsRunning => Status == RepairStatus.Running;

    /// <summary>The drive the console's run was for.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial ToolDrive? RanDrive { get; set; }

    /// <summary>"Check C:\ at the next restart?" is showing.</summary>
    [ObservableProperty] public partial bool IsCheckConfirmOpen { get; set; }

    public string StatusText => Status switch
    {
        RepairStatus.Running => L.T("ToolDriveRunning", Letter(RanDrive?.Letter ?? 'C')),
        RepairStatus.Succeeded => L.T("ToolDriveSucceeded", Letter(RanDrive?.Letter ?? 'C')),
        RepairStatus.Failed => L.T("ToolDriveFailedStatus", Letter(RanDrive?.Letter ?? 'C')),
        RepairStatus.Cancelled => L.T("ToolRepairCancelled"),
        _ => Drives.Count == 0 && _loaded ? L.T("ToolDriveNone") : L.T("ToolDriveIdle"),
    };

    /// <summary>Everything in the console, for Copy.</summary>
    public string ConsoleText
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var l in Lines) sb.AppendLine(l.Text);
            return sb.ToString();
        }
    }

    /// <summary>"C:\".</summary>
    public static string Letter(char letter) => L.T("ToolDriveLetter", char.ToUpperInvariant(letter));

    /// <summary>"Windows · 120 GB free of 476 GB · SSD".</summary>
    public static string Detail(ToolDrive d)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(d.Label)) parts.Add(d.Label);
        if (d.TotalBytes > 0) parts.Add(L.T("ToolDriveFree", Format.Bytes(d.FreeBytes), Format.Bytes(d.TotalBytes)));
        if (d.IsSsd is { } ssd) parts.Add(ssd ? L.T("ToolDriveSsd") : L.T("ToolDriveHdd"));
        return string.Join(" · ", parts);
    }

    internal override Task OpenedAsync() => LoadDrivesAsync(force: true);

    /// <summary>Reads the drives (once, unless <paramref name="force"/>). The picked drive stays picked when it is
    /// still there; otherwise C:, else the first one.</summary>
    public async Task LoadDrivesAsync(bool force = false)
    {
        if (_loaded && !force) return;
        try
        {
            var drives = await Tools.GetDrivesAsync(CancellationToken.None);
            var keep = SelectedDrive?.Letter;
            Drives.Clear();
            foreach (var d in drives.OrderBy(d => d.Letter)) Drives.Add(d);
            SelectedDrive = Drives.FirstOrDefault(d => d.Letter == keep)
                ?? Drives.FirstOrDefault(d => d.Letter is 'C' or 'c')
                ?? Drives.FirstOrDefault();
        }
        catch (Exception e) { Say(UserMessages.Error(e)); }
        finally
        {
            _loaded = true;
            OnPropertyChanged(nameof(StatusText));
        }
    }

    [RelayCommand]
    private void SelectDrive(ToolDrive? drive)
    {
        if (drive is null || IsRunning || SelectedDrive == drive) return;
        SelectedDrive = drive;
        Sound.Play(SoundEvent.Select);
    }

    private bool CanAct() => !IsRunning && !IsBusy && SelectedDrive is not null;

    private protected override void BusyChanged()
    {
        OptimizeCommand.NotifyCanExecuteChanged();
        CheckAtRestartCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task OptimizeAsync()
    {
        if (SelectedDrive is not { } drive) return;
        if (!await HelperReadyAsync()) return;
        Lines.Clear();
        RanDrive = drive;
        Status = RepairStatus.Running;
        Sound.Play(SoundEvent.Scan);
        string? lastError = null;
        try
        {
            var r = await Tools.OptimizeDriveAsync(drive.Letter, new UiProgress<ConsoleLine>(l =>
            {
                if (l.IsError) lastError = l.Text;
                Add(l);
            }), CancellationToken.None);
            Status = r.Failed == 0 ? RepairStatus.Succeeded : RepairStatus.Failed;
            if (r.Failed == 0)
            {
                Say(UserMessages.Success(StatusText));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                Say(UserMessages.Failure(r.Message ?? lastError ?? L.T("ToolDriveFailed")));
                Sound.Play(SoundEvent.Error);
            }
        }
        catch (Exception e)
        {
            Status = RepairStatus.Failed;
            Fail(e);
        }
    }

    /// <summary>"Check at next restart": asks first.</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private void CheckAtRestart()
    {
        if (!CanAct()) return;
        IsCheckConfirmOpen = true;
        Sound.Play(SoundEvent.Open);
    }

    [RelayCommand]
    private async Task ConfirmCheckAsync()
    {
        IsCheckConfirmOpen = false;
        if (SelectedDrive is not { } drive || !CanAct()) return;
        if (!await HelperReadyAsync()) return;
        IsBusy = true;
        try
        {
            var r = await Tools.ScheduleCheckDiskAsync(drive.Letter, CancellationToken.None);
            if (r.Failed == 0)
            {
                Say(UserMessages.Success(L.T("ToolDriveCheckScheduled", Letter(drive.Letter))));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                Say(UserMessages.Failure(r.Message ?? L.T("ToolDriveCheckFailed", Letter(drive.Letter))));
                Sound.Play(SoundEvent.Error);
            }
        }
        catch (Exception e) { Fail(e); }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void CancelCheck()
    {
        IsCheckConfirmOpen = false;
        Sound.Play(SoundEvent.Close);
    }

    private void Add(ConsoleLine line)
    {
        Lines.Add(line);
        while (Lines.Count > MaxLines) Lines.RemoveAt(0);
    }

    /// <summary>The page copied the console to the clipboard.</summary>
    public void Copied()
    {
        Say(UserMessages.Success(L.T("ToolRepairCopied")));
        Sound.Play(SoundEvent.Tock);
    }
}
