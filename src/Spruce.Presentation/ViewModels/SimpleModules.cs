using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.Presentation.ViewModels;

/// <summary>A row with a check box around any model record. <paramref name="canSelect"/> false (an item the delete guard
/// refuses) keeps it unticked whoever asks: the constructor, a click or a select-all.</summary>
public sealed partial class Selectable<T>(T model, bool selected = false, bool canSelect = true) : ObservableObject
{
    private bool _isSelected = selected && canSelect;

    [ObservableProperty] public partial T Model { get; set; } = model;

    /// <summary>False when the row can't be ticked (it is shown greyed with its reason).</summary>
    public bool CanSelect { get; } = canSelect;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value && CanSelect);
    }
    /// <summary>Per-row progress 0..1 while an operation runs on it.</summary>
    [ObservableProperty] public partial double Progress { get; set; }
    /// <summary>Short status after an operation ("Updated", "Failed").</summary>
    [ObservableProperty] public partial string? Status { get; set; }
}

public sealed partial class SmartCareViewModel : ModuleViewModelBase
{
    public SmartCareViewModel(ModuleContext context) : base(ModuleId.Smart, context)
    {
        Flow!.ScanCompleted += async (_, _) => await LoadRecommendationsAsync();
    }

    /// <summary>Up to five fixed-rule tips shown under the result cards.</summary>
    public ObservableCollection<Recommendation> Recommendations { get; } = [];

    public async Task LoadRecommendationsAsync()
    {
        try
        {
            var list = await Context.Services.Scan.GetRecommendationsAsync(CancellationToken.None);
            Recommendations.Clear();
            foreach (var r in list.Take(5)) Recommendations.Add(r);
        }
        catch (Exception) { /* tips are optional */ }
    }

    [RelayCommand]
    private void OpenRecommendation(Recommendation? r)
    {
        if (r is not null) Context.Navigation.GoTo(r.Target, r.Sub);
    }
}

public sealed partial class CleanupViewModel : ModuleViewModelBase
{
    public CleanupViewModel(ModuleContext context) : base(ModuleId.Cleanup, context)
    {
        Flow!.RunCompleted += async (_, _) => await LoadHeldAsync();
    }

    /// <summary>Recent cleanups still in the 7-day holding folder ("Undo cleanup").</summary>
    public ObservableCollection<HeldCleanup> Held { get; } = [];

    [ObservableProperty] public partial string? Message { get; set; }

    public bool HasHeld => Held.Count > 0;

    protected override Task OnFirstActivateAsync() => LoadHeldAsync();

    public async Task LoadHeldAsync()
    {
        try
        {
            var list = await Context.Services.Clean.GetHeldAsync(CancellationToken.None);
            Held.Clear();
            foreach (var h in list) Held.Add(h);
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
        OnPropertyChanged(nameof(HasHeld));
    }

    [RelayCommand]
    private async Task UndoCleanupAsync(HeldCleanup? held)
    {
        held ??= Held.FirstOrDefault();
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

/// <summary>My Clutter: the scan flow, then one review pane per tab (large &amp; old, duplicates, similar photos,
/// downloads), and Space Lens as the last tab (owner 2026-12-08: Space Lens lives inside My Clutter).</summary>
public sealed partial class ClutterViewModel : ModuleViewModelBase
{
    /// <summary>The tab key of Space Lens.</summary>
    public const string LensTab = "lens";

    private readonly Dictionary<ClutterTab, ReviewViewModel> _reviews = [];
    private CancellationTokenSource? _cts;

    public ClutterViewModel(ModuleContext context) : base(ModuleId.Clutter, context)
    {
        Flow!.ScanCompleted += (_, result) => SeedFromScan(result);
        Lens = new SpaceLensViewModel(context);
    }

    /// <summary>Space Lens, shown in the "Space Lens" tab (the shell hands out this one for ModuleId.Lens).</summary>
    public SpaceLensViewModel Lens { get; }

    /// <summary>The Space Lens tab is showing.</summary>
    public bool IsLensTab => SelectedTab == LensTab;

    public override IReadOnlyList<TabItem> Tabs { get; } =
    [
        new("", L.T("TabOverview")),
        new("large", L.T("ClutterTabLarge")),
        new("duplicates", L.T("ClutterTabDuplicates")),
        new("photos", L.T("ClutterTabPhotos")),
        new("downloads", L.T("ClutterTabDownloads")),
        new(LensTab, L.T("ModuleLens")),
    ];

    public static ClutterTab? TabFor(string key) => key switch
    {
        "large" => ClutterTab.LargeOld,
        "duplicates" => ClutterTab.Duplicates,
        "photos" => ClutterTab.SimilarPhotos,
        "downloads" => ClutterTab.Downloads,
        _ => null,
    };

    public static string KeyFor(ClutterTab tab) => tab switch
    {
        ClutterTab.LargeOld => "large",
        ClutterTab.Duplicates => "duplicates",
        ClutterTab.SimilarPhotos => "photos",
        _ => "downloads",
    };

    [ObservableProperty] public partial ReviewViewModel? TabReview { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial double LoadProgress { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    protected override async Task OnTabSelectedAsync(string tab)
    {
        OnPropertyChanged(nameof(IsLensTab));
        if (tab == LensTab) { await Lens.ActivateAsync(); return; }
        if (TabFor(tab) is not { } t) { TabReview = null; return; }
        if (_reviews.TryGetValue(t, out var cached)) { TabReview = cached; return; }
        await LoadTabAsync(t);
    }

    public async Task LoadTabAsync(ClutterTab tab)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        IsLoading = true;
        LoadProgress = 0;
        TabReview = null;
        try
        {
            var cats = await Context.Services.Clutter.ScanAsync(tab, new UiProgress<ScanProgress>(p => LoadProgress = p.Fraction), cts.Token);
            var review = MakeReview(tab, cats);
            _reviews[tab] = review;
            if (TabFor(SelectedTab) == tab) TabReview = review;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception e) { Message = UserMessages.Error(e); Sound.Play(SoundEvent.Error); }
        finally { if (_cts == cts) IsLoading = false; }
    }

    private void SeedFromScan(ModuleScanResult result)
    {
        foreach (ClutterTab tab in Enum.GetValues<ClutterTab>())
        {
            var cats = result.Categories.Where(c => c.CardKey == KeyFor(tab)).ToList();
            if (cats.Count > 0) _reviews[tab] = MakeReview(tab, cats);
        }
    }

    private ReviewViewModel MakeReview(ClutterTab tab, IReadOnlyList<ReviewCategory> cats)
    {
        var review = new ReviewViewModel(Tabs.First(t => t.Key == KeyFor(tab)).Label, cats, L.T("ClutterRemove"), Context.Clock.Now);
        review.RunHandler = () => RemoveSelectedAsync(review);
        review.BackHandler = () => SelectedTab = "";
        return review;
    }

    /// <summary>Moves the selected files to the Recycle Bin (never deletes outright).</summary>
    public async Task RemoveSelectedAsync(ReviewViewModel review)
    {
        var ids = review.SelectedIds();
        if (ids.Count == 0) return;
        Sound.Play(SoundEvent.Sweep);
        try
        {
            var bytes = await Context.Services.Clutter.MoveToRecycleBinAsync(ids, CancellationToken.None);
            review.RemoveItems(ids);
            Message = UserMessages.Success(L.Plural("ClutterMoved", ids.Count, Format.Bytes(bytes)));
            Sound.Play(SoundEvent.Done);
        }
        catch (Exception e)
        {
            Message = UserMessages.Error(e);
            Sound.Play(SoundEvent.Error);
        }
    }
}
