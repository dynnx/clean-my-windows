using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.Presentation.ViewModels;

public enum LensState { Idle, Scanning, Map }

/// <summary>A folder or file in the Space Lens sunburst.</summary>
public sealed partial class SpaceNodeViewModel : ObservableObject
{
    private readonly SpaceLensViewModel _owner;
    private List<SpaceNodeViewModel>? _children;

    internal SpaceNodeViewModel(SpaceNode model, SpaceNodeViewModel? parent, SpaceLensViewModel owner)
    {
        Model = model;
        Parent = parent;
        _owner = owner;
        SizeBytes = model.SizeBytes;
    }

    public SpaceNode Model { get; }
    public SpaceNodeViewModel? Parent { get; }
    public string Name => Model.Name;
    public string Path => Model.Path;
    public bool IsFolder => Model.IsFolder;
    public bool HasChildren => Model.Children.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText), nameof(FractionOfParent))]
    public partial long SizeBytes { get; set; }

    public string SizeText => Format.Bytes(SizeBytes);

    /// <summary>Share of the parent's size, 0..1 (the ring segment's sweep).</summary>
    public double FractionOfParent => Parent is { SizeBytes: > 0 } p ? (double)SizeBytes / p.SizeBytes : 1;

    /// <summary>Where the segment starts inside the parent's sweep, 0..1 (children are sorted largest first).</summary>
    public double StartInParent
    {
        get
        {
            if (Parent is null || Parent.SizeBytes <= 0) return 0;
            long before = 0;
            foreach (var s in Parent.Children) { if (s == this) break; before += s.SizeBytes; }
            return (double)before / Parent.SizeBytes;
        }
    }

    /// <summary>Children, largest first (built on first access).</summary>
    public IReadOnlyList<SpaceNodeViewModel> Children =>
        _children ??= Model.Children.OrderByDescending(c => c.SizeBytes).Select(c => new SpaceNodeViewModel(c, this, _owner)).ToList();

    /// <summary>Why the delete guard refuses this item (shown greyed with the reason), or null.</summary>
    public string? NotRemovableReason => Model.NotRemovableReason;

    /// <summary>False for an item the delete guard refuses: it can't be ticked and is never sent to the Recycle Bin.</summary>
    public bool CanRemove => Model.NotRemovableReason is null;

    /// <summary>Ticked for removal. An item that can't be removed stays unticked, whoever asks.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value && !CanRemove) value = false;
            if (SetProperty(ref _isSelected, value)) _owner.OnNodeSelectionChanged(this, value);
        }
    }

    private bool _isSelected;

    internal void RemoveChild(SpaceNodeViewModel child)
    {
        _children?.Remove(child);
        OnPropertyChanged(nameof(Children));
    }
}

/// <summary>Space Lens: pick a drive, scan, then zoom through a sunburst with a breadcrumb.</summary>
public sealed partial class SpaceLensViewModel : ModuleViewModelBase
{
    private CancellationTokenSource? _cts;

    public SpaceLensViewModel(ModuleContext context) : base(ModuleId.Lens, context, withFlow: false) { }

    public ObservableCollection<DriveSummary> Drives { get; } = [];
    /// <summary>Root → … → Current. Click a crumb to zoom back out to it.</summary>
    public ObservableCollection<SpaceNodeViewModel> Breadcrumb { get; } = [];
    /// <summary>Items ticked for removal (from anywhere in the tree).</summary>
    public ObservableCollection<SpaceNodeViewModel> SelectedItems { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(StopCommand), nameof(RemoveSelectedCommand))]
    [NotifyPropertyChangedFor(nameof(PrimaryLabel))]
    public partial LensState State { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    public partial DriveSummary? SelectedDrive { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string Ticker { get; set; } = "";
    [ObservableProperty] public partial SpaceNodeViewModel? Root { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ZoomOutCommand))]
    public partial SpaceNodeViewModel? Current { get; set; }

    /// <summary>Segment under the pointer: the centre label shows its name and size.</summary>
    [ObservableProperty] public partial SpaceNodeViewModel? Hovered { get; set; }

    [ObservableProperty] public partial string? Message { get; set; }

    /// <summary>The remove confirmation sheet is open.</summary>
    [ObservableProperty] public partial bool IsConfirmingRemove { get; set; }

    public string PrimaryLabel => State == LensState.Scanning ? L.T("Stop") : L.T("Scan");
    public long SelectedBytes => EffectiveSelection().Sum(n => n.SizeBytes);

    /// <summary>The ticked items minus any whose parent folder is also ticked (no double counting).</summary>
    public IReadOnlyList<SpaceNodeViewModel> EffectiveSelection()
    {
        var set = SelectedItems.ToHashSet();
        return SelectedItems.Where(n => n.CanRemove).Where(n => { for (var p = n.Parent; p is not null; p = p.Parent) if (set.Contains(p)) return false; return true; }).ToList();
    }
    public string SelectedText => SelectedItems.Count == 0 ? "" : L.Plural("LensSelectedItems", EffectiveSelection().Count, Format.Bytes(SelectedBytes));
    public string? DriveUsageText => SelectedDrive is { } d ? L.T("LensDriveUsage", Format.Bytes(d.TotalBytes - d.FreeBytes), Format.Bytes(d.TotalBytes)) : null;

    partial void OnSelectedDriveChanged(DriveSummary? value) => OnPropertyChanged(nameof(DriveUsageText));

    protected override async Task OnFirstActivateAsync()
    {
        try
        {
            foreach (var d in await Context.Services.SpaceLens.GetDrivesAsync(CancellationToken.None)) Drives.Add(d);
            SelectedDrive ??= Drives.FirstOrDefault();
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
    }

    private bool CanScan() => State != LensState.Scanning && SelectedDrive is not null;

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        if (SelectedDrive is null) return;
        _cts?.Dispose();
        var cts = _cts = new CancellationTokenSource();
        State = LensState.Scanning;
        Progress = 0;
        SelectedItems.Clear();
        Sound.Play(SoundEvent.Scan);
        try
        {
            var tree = await Context.Services.SpaceLens.ScanAsync(SelectedDrive.Root, new UiProgress<ScanProgress>(p =>
            {
                if (cts.IsCancellationRequested) return;
                Progress = p.Fraction;
                Ticker = Format.MiddleTrim(p.Ticker);
            }), cts.Token);
            if (cts.IsCancellationRequested) return;
            Root = new SpaceNodeViewModel(tree, null, this);
            SetCurrent(Root);
            State = LensState.Map;
            Sound.Play(SoundEvent.Found);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception e)
        {
            Message = UserMessages.Error(e);
            State = LensState.Idle;
            Sound.Play(SoundEvent.Error);
        }
        finally { Ticker = ""; OnSelectionChanged(); }
    }

    [RelayCommand(CanExecute = nameof(IsScanningNow))]
    private void Stop()
    {
        _cts?.Cancel();
        State = Root is null ? LensState.Idle : LensState.Map;
        Sound.Play(SoundEvent.Tock);
    }

    private bool IsScanningNow() => State == LensState.Scanning;

    /// <summary>Click a folder segment: it becomes the centre.</summary>
    [RelayCommand]
    private void ZoomIn(SpaceNodeViewModel? node)
    {
        if (node is null || !node.HasChildren || node == Current) return;
        SetCurrent(node);
        Sound.Play(SoundEvent.Tock);
    }

    private bool CanZoomOut() => Current?.Parent is not null;

    /// <summary>Click the centre: back up one level.</summary>
    [RelayCommand(CanExecute = nameof(CanZoomOut))]
    private void ZoomOut()
    {
        if (Current?.Parent is { } p) { SetCurrent(p); Sound.Play(SoundEvent.Tock); }
    }

    [RelayCommand]
    private void NavigateTo(SpaceNodeViewModel? crumb)
    {
        if (crumb is null || crumb == Current) return;
        SetCurrent(crumb);
        Sound.Play(SoundEvent.Tock);
    }

    private bool CanRemove() => State == LensState.Map && SelectedItems.Count > 0;

    /// <summary>First press opens the confirmation sheet, second moves the items to the Recycle Bin.</summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveSelectedAsync()
    {
        if (!IsConfirmingRemove) { IsConfirmingRemove = true; Sound.Play(SoundEvent.Open); return; }
        IsConfirmingRemove = false;
        var picked = EffectiveSelection();
        if (picked.Count == 0) return;
        Sound.Play(SoundEvent.Sweep);
        try
        {
            var bytes = await Context.Services.SpaceLens.RemoveAsync(picked.Select(n => n.Path).ToList(), CancellationToken.None);
            foreach (var n in SelectedItems.ToList()) n.IsSelected = false;
            foreach (var n in picked)
            {
                for (var p = n.Parent; p is not null; p = p.Parent) p.SizeBytes -= n.SizeBytes;
                n.Parent?.RemoveChild(n);
            }
            Message = UserMessages.Success(L.T("LensMoved", Format.Bytes(bytes)));
            Sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { Message = UserMessages.Error(e); Sound.Play(SoundEvent.Error); }
        OnSelectionChanged();
    }

    [RelayCommand]
    private void CancelRemove() => IsConfirmingRemove = false;

    /// <summary>Ticks every item in the current folder that can be removed; items the delete guard refuses are skipped.</summary>
    [RelayCommand]
    private void SelectAll()
    {
        if (Current is null) return;
        foreach (var n in Current.Children) if (n.CanRemove) n.IsSelected = true;
    }

    private void SetCurrent(SpaceNodeViewModel node)
    {
        Current = node;
        Breadcrumb.Clear();
        var chain = new List<SpaceNodeViewModel>();
        for (var n = node; n is not null; n = n.Parent) chain.Add(n);
        chain.Reverse();
        foreach (var n in chain) Breadcrumb.Add(n);
    }

    internal void OnNodeSelectionChanged(SpaceNodeViewModel node, bool selected)
    {
        if (selected && !SelectedItems.Contains(node)) SelectedItems.Add(node);
        else if (!selected) SelectedItems.Remove(node);
        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedText));
        RemoveSelectedCommand.NotifyCanExecuteChanged();
    }
}
