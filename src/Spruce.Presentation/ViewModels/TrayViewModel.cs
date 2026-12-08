using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

/// <summary>One live tile in the tray flyout, with up to 60 samples for its sparkline.</summary>
public sealed partial class MetricTileViewModel(string key, string title) : ObservableObject
{
    public const int HistoryLength = 60;

    public string Key { get; } = key;
    public string Title { get; } = title;

    [ObservableProperty] public partial string ValueText { get; set; } = "–";
    [ObservableProperty] public partial string SubText { get; set; } = "";
    /// <summary>0..1 for the tile's meter.</summary>
    [ObservableProperty] public partial double Fraction { get; set; }
    [ObservableProperty] public partial bool IsVisible { get; set; } = true;

    /// <summary>Oldest first, at most 60 values. For network: download (bytes/s).</summary>
    public ObservableCollection<double> History { get; } = [];
    /// <summary>Second sparkline (network: upload bytes/s). Empty for other tiles.</summary>
    public ObservableCollection<double> SecondaryHistory { get; } = [];

    public double HistoryMax => Math.Max(History.DefaultIfEmpty(0).Max(), SecondaryHistory.DefaultIfEmpty(0).Max());

    internal void Push(double value, double? secondary = null)
    {
        Add(History, value);
        if (secondary is { } s) Add(SecondaryHistory, s);
        OnPropertyChanged(nameof(HistoryMax));
    }

    private static void Add(ObservableCollection<double> list, double v)
    {
        list.Add(v);
        while (list.Count > HistoryLength) list.RemoveAt(0);
    }
}

/// <summary>The tray "Menu" flyout: CPU, memory, disk, network, battery; Free up RAM; Smart Care.</summary>
public sealed partial class TrayViewModel : ObservableObject
{
    private readonly ISystemStatusService _status;
    private readonly ShellViewModel _shell;
    private readonly ISoundService _sound;
    private readonly HelperNoticeViewModel? _helper;
    private CancellationTokenSource? _cts;

    /// <param name="helper">The shell's helper notice: Free up RAM needs the helper, and without it the helper sheet
    /// says what is needed.</param>
    public TrayViewModel(ISystemStatusService status, ShellViewModel shell, ISoundService sound, HelperNoticeViewModel? helper = null)
    {
        _status = status;
        _shell = shell;
        _sound = sound;
        _helper = helper;
        Battery.IsVisible = false;
        Tiles = [Cpu, Memory, Disk, Network];
    }

    public MetricTileViewModel Cpu { get; } = new("cpu", L.T("TrayCpu"));
    public MetricTileViewModel Memory { get; } = new("memory", L.T("TrayMemory"));
    public MetricTileViewModel Disk { get; } = new("disk", L.T("TrayDisk"));
    public MetricTileViewModel Network { get; } = new("network", L.T("TrayNetwork"));
    public MetricTileViewModel Battery { get; } = new("battery", L.T("TrayBattery"));

    /// <summary>The 2 × 2 grid, in order. Battery is a separate row (visible only on laptops).</summary>
    public IReadOnlyList<MetricTileViewModel> Tiles { get; }

    public ObservableCollection<string> Notices { get; } = [];

    [ObservableProperty] public partial bool DefenderOk { get; set; } = true;
    [ObservableProperty] public partial SystemMetrics? Latest { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FreeRamCommand))]
    public partial bool IsFreeingRam { get; set; }

    /// <summary>Starts the metrics stream (call when the flyout opens). Returns when stopped.</summary>
    public async Task StartAsync(TimeSpan? interval = null)
    {
        Stop();
        var cts = _cts = new CancellationTokenSource();
        IsRunning = true;
        try
        {
            await foreach (var m in _status.WatchAsync(interval ?? TimeSpan.FromSeconds(1), cts.Token))
                Apply(m);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        finally
        {
            if (_cts == cts) IsRunning = false;
        }
    }

    /// <summary>Stops the stream (call when the flyout closes).</summary>
    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        IsRunning = false;
    }

    public void Apply(SystemMetrics m)
    {
        Latest = m;

        Cpu.ValueText = Format.Percent(m.CpuPercent / 100);
        Cpu.SubText = m.CpuPercent >= 80 ? L.T("TrayBusy") : L.T("TrayNormal");
        Cpu.Fraction = Math.Clamp(m.CpuPercent / 100, 0, 1);
        Cpu.Push(m.CpuPercent);

        var memFrac = m.MemoryTotalBytes > 0 ? (double)m.MemoryUsedBytes / m.MemoryTotalBytes : 0;
        Memory.ValueText = Format.Bytes(m.MemoryUsedBytes);
        Memory.SubText = L.T("TrayMemoryFree", Format.Bytes(Math.Max(0, m.MemoryTotalBytes - m.MemoryUsedBytes)));
        Memory.Fraction = memFrac;
        Memory.Push(memFrac * 100);

        var diskUsedFrac = m.DiskTotalBytes > 0 ? 1 - (double)m.DiskFreeBytes / m.DiskTotalBytes : 0;
        Disk.ValueText = Format.Bytes(m.DiskFreeBytes);
        Disk.SubText = L.T("TrayDiskFreeOf", Format.Bytes(m.DiskTotalBytes));
        Disk.Fraction = diskUsedFrac;
        Disk.Push(diskUsedFrac * 100);

        Network.ValueText = L.T("TrayNetDown", Format.Speed(m.NetDownBytesPerSec));
        Network.SubText = L.T("TrayNetUp", Format.Speed(m.NetUpBytesPerSec));
        Network.Fraction = 0;
        Network.Push(m.NetDownBytesPerSec, m.NetUpBytesPerSec);

        if (m.BatteryPercent is { } b)
        {
            Battery.IsVisible = true;
            Battery.ValueText = Format.Percent(b / 100.0);
            Battery.SubText = m.Charging ? L.T("TrayCharging") : L.T("TrayOnBattery");
            Battery.Fraction = b / 100.0;
            Battery.Push(b);
        }
        else Battery.IsVisible = false;

        DefenderOk = m.DefenderOk;
        UpdateNotices(m, diskUsedFrac);
    }

    private void UpdateNotices(SystemMetrics m, double diskUsedFrac)
    {
        var next = new List<string>();
        if (m.RecycleBinBytes > 5_000_000_000) next.Add(L.T("TrayRecycleBinHolds", Format.Bytes(m.RecycleBinBytes)));
        if (diskUsedFrac > 0.9) next.Add(L.T("TrayDiskAlmostFull", Format.Percent(0.9)));
        if (!m.DefenderOk) next.Add(L.T("TrayDefenderAttention"));
        if (next.SequenceEqual(Notices)) return;
        Notices.Clear();
        foreach (var n in next) Notices.Add(n);
    }

    private bool CanFreeRam() => !IsFreeingRam;

    [RelayCommand(CanExecute = nameof(CanFreeRam))]
    private async Task FreeRamAsync()
    {
        IsFreeingRam = true;
        try
        {
            _sound.Play(SoundEvent.Sweep);
            var freed = await _status.FreeRamAsync(CancellationToken.None);
            Message = UserMessages.Success(freed > 0 ? L.T("TrayFreedMemory", Format.Bytes(freed)) : L.T("TrayMemoryGood"));
            _sound.Play(SoundEvent.Done);
        }
        catch (Exception e)
        {
            Message = HelperNoticeViewModel.Fail(_helper, e, ModuleId.Performance);
            _sound.Play(SoundEvent.Error);
        }
        finally { IsFreeingRam = false; }
    }

    [RelayCommand]
    private Task SmartCareAsync() => _shell.StartSmartCareAsync();

    [RelayCommand]
    private void OpenApp() => _shell.GoTo(_shell.SelectedModuleId);
}
