using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels.Tools;

/// <summary>One System Repair job the panel offers. CanStop: the helper may end it part-way (its job is "killable").
/// SFC and DISM are not: killing them mid-way can leave Windows worse off, so the helper runs them to the end.</summary>
public sealed record RepairJob(RepairKind Kind, string Name, string Detail, bool CanStop = false);

public enum RepairStatus { Idle, Running, Succeeded, Failed, Cancelled }

/// <summary>
/// System Repair: System File Checker, DISM RestoreHealth and component cleanup, one at a time, with the tool's own
/// output in a live console (what Windows prints, line by line), the status and Copy. Stop is offered only for a job the
/// helper may end part-way; SFC and DISM run to the end (the panel says so), so the panel never says "Stopped" while
/// they still run.
/// </summary>
public sealed partial class RepairToolViewModel : ToolPanelViewModel
{
    /// <summary>The console keeps this many lines (older ones drop off the top).</summary>
    public const int MaxLines = 4000;

    private CancellationTokenSource? _cts;

    internal RepairToolViewModel(ToolsViewModel owner) : base(owner, ToolIds.Repair)
    {
        Jobs =
        [
            new(RepairKind.SystemFileCheck, L.T("ToolRepairSfc"), L.T("ToolRepairSfcDesc")),
            new(RepairKind.DismRestoreHealth, L.T("ToolRepairDism"), L.T("ToolRepairDismDesc")),
            new(RepairKind.DismComponentCleanup, L.T("ToolRepairCleanup"), L.T("ToolRepairCleanupDesc")),
        ];
        SelectedJob = Jobs[0];
    }

    public IReadOnlyList<RepairJob> Jobs { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    public partial RepairJob? SelectedJob { get; set; }

    /// <summary>The console's lines, oldest first.</summary>
    public ObservableCollection<ConsoleLine> Lines { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(IsRunning), nameof(StopNote))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(StopCommand))]
    public partial RepairStatus Status { get; set; }

    public bool IsRunning => Status == RepairStatus.Running;

    /// <summary>The running job can't be stopped safely: why Stop is off.</summary>
    public string? StopNote => IsRunning && RanJob is { CanStop: false } job ? L.T("ToolRepairCantStop", job.Name) : null;

    /// <summary>The job that ran (or runs) in the console.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StopNote))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial RepairJob? RanJob { get; set; }

    public string StatusText => Status switch
    {
        RepairStatus.Running => L.T("ToolRepairRunning", RanJob?.Name ?? ""),
        RepairStatus.Succeeded => L.T("ToolRepairSucceeded", RanJob?.Name ?? ""),
        RepairStatus.Failed => L.T("ToolRepairFailedStatus", RanJob?.Name ?? ""),
        RepairStatus.Cancelled => L.T("ToolRepairCancelled"),
        _ => L.T("ToolRepairIdle"),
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

    private bool CanRun() => !IsRunning && SelectedJob is not null;

    [RelayCommand]
    private void Pick(RepairJob? job)
    {
        if (job is null || IsRunning || SelectedJob == job) return;
        SelectedJob = job;
        Sound.Play(SoundEvent.Select);
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (SelectedJob is not { } job) return;
        if (!await HelperReadyAsync()) return;
        _cts?.Dispose();
        var cts = _cts = new CancellationTokenSource();
        Lines.Clear();
        RanJob = job;
        Status = RepairStatus.Running;
        Sound.Play(SoundEvent.Scan);
        string? lastError = null;
        try
        {
            // A job that can't be stopped keeps its call alive to the end: cancelling the call would only stop waiting
            // while the helper carries on (and holds its change lock), and the panel would wrongly say "Stopped".
            var r = await Tools.RunRepairAsync(job.Kind, new UiProgress<ConsoleLine>(l =>
            {
                if (l.IsError) lastError = l.Text;
                Add(l);
            }), job.CanStop ? cts.Token : CancellationToken.None);
            if (cts.IsCancellationRequested) { Status = RepairStatus.Cancelled; return; }
            Status = r.Failed == 0 ? RepairStatus.Succeeded : RepairStatus.Failed;
            if (r.Failed == 0)
            {
                Say(UserMessages.Success(StatusText + (r.RestartNeeded ? L.T("RestartToFinish") : "")));
                Sound.Play(SoundEvent.Done);
            }
            else
            {
                Say(UserMessages.Failure(r.Message ?? lastError ?? L.T("ToolRepairFailed")));
                Sound.Play(SoundEvent.Error);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            Status = RepairStatus.Cancelled;
            Add(new ConsoleLine(L.T("ToolRepairCancelledLine")));
        }
        catch (Exception e)
        {
            Status = RepairStatus.Failed;
            Fail(e);
        }
    }

    private bool CanStop() => IsRunning && RanJob is { CanStop: true };

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        if (!CanStop()) return;
        _cts?.Cancel();
        Sound.Play(SoundEvent.Tock);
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
