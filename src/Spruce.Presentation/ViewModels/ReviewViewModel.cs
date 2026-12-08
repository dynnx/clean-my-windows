using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.Presentation.ViewModels;

public enum ReviewSort { Size, Name, Date }

public sealed partial class ReviewItemViewModel : ObservableObject
{
    private readonly ReviewCategoryViewModel _owner;

    internal ReviewItemViewModel(ReviewItem model, ReviewCategoryViewModel owner, DateTimeOffset now)
    {
        Model = model;
        _owner = owner;
        IsSelected = model.Selected && model.NotRemovableReason is null;
        DateText = model.Date is { } d ? Format.Ago(d, now) : null;
    }

    public ReviewItem Model { get; }
    public string Id => Model.Id;
    public string Name => Model.Name;
    public string? Detail => Model.Detail;
    public long SizeBytes => Model.SizeBytes ?? 0;
    public string? SizeText => Model.SizeBytes is { } s ? Format.Bytes(s) : null;
    public string? DateText { get; }
    public Risk Risk => Model.Risk;
    public bool IsExpert => Model.Risk == Risk.Expert;
    public string? IconKey => Model.IconKey;
    public ReviewCategoryViewModel Category => _owner;

    /// <summary>Why the delete guard refuses this item (shown greyed with the reason), or null.</summary>
    public string? NotRemovableReason => Model.NotRemovableReason;

    /// <summary>False for an item the delete guard refuses: it can't be selected.</summary>
    public bool CanRemove => Model.NotRemovableReason is null;

    /// <summary>Ticked for the run. An item that can't be removed stays unticked, whoever asks.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value && !CanRemove) value = false;
            if (SetProperty(ref _isSelected, value)) _owner.OnItemChanged();
        }
    }

    private bool _isSelected;
}

public sealed partial class ReviewCategoryViewModel : ObservableObject
{
    private readonly ReviewViewModel _owner;
    private bool _bulk;

    internal ReviewCategoryViewModel(ReviewCategory model, ReviewViewModel owner, DateTimeOffset now)
    {
        Model = model;
        _owner = owner;
        Items = model.Items.Select(i => new ReviewItemViewModel(i, this, now)).ToList();
    }

    public ReviewCategory Model { get; }
    public string Id => Model.Id;
    public string Name => Model.Name;
    public string CardKey => Model.CardKey;
    public string? Note => Model.Note;
    public string? IconKey => Model.IconKey;
    public IReadOnlyList<ReviewItemViewModel> Items { get; }

    public int Count => Items.Count;
    public long TotalBytes => Items.Sum(i => i.SizeBytes);
    public int SelectedCount => Items.Count(i => i.IsSelected);
    public long SelectedBytes => Items.Where(i => i.IsSelected).Sum(i => i.SizeBytes);
    public string SelectedBytesText => Format.Bytes(SelectedBytes);

    /// <summary>
    /// Tri-state: true = all selected, false = none, null = some. Empty category = false.
    /// Setting true/false selects/clears every item (not only the visible ones); setting null selects all
    /// (a CheckBox click from the mixed state means "select all").
    /// </summary>
    public bool? IsChecked
    {
        get
        {
            // Items that can't be removed never count: "all" means every item that can be ticked.
            int removable = Items.Count(i => i.CanRemove);
            if (removable == 0) return false;
            int n = SelectedCount;
            return n == 0 ? false : n == removable ? true : null;
        }
        set => SetAll(value ?? true);
    }

    [RelayCommand]
    private void Toggle() => SetAll(IsChecked != true);

    public void SetAll(bool selected)
    {
        _bulk = true;
        try { foreach (var i in Items) i.IsSelected = selected; }
        finally { _bulk = false; }
        OnItemChanged();
    }

    internal void OnItemChanged()
    {
        if (_bulk) return;
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedBytesText));
        _owner.OnSelectionChanged();
    }
}

/// <summary>The two-column "Review details" pane: categories on the left, items on the right, a footer button.</summary>
public sealed partial class ReviewViewModel : ObservableObject
{
    private bool _bulk;
    private readonly DateTimeOffset _now;

    public ReviewViewModel(string title, IEnumerable<ReviewCategory> categories, string footerLabel, DateTimeOffset now)
    {
        _now = now;
        Title = title;
        FooterLabel = footerLabel;
        Categories = new ObservableCollection<ReviewCategoryViewModel>(categories.Select(c => new ReviewCategoryViewModel(c, this, now)));
        SelectedCategory = Categories.FirstOrDefault();
        RebuildVisible();
    }

    public string Title { get; }
    public string FooterLabel { get; }

    /// <summary>Replaces the whole footer text (e.g. "Install helper" while the app shows example data).</summary>
    public string? FooterOverride { get; init; }
    public ObservableCollection<ReviewCategoryViewModel> Categories { get; }
    /// <summary>The shown category's items after search and sort. Rebuilt with one Reset per change, so a list of
    /// thousands redraws once instead of once per row.</summary>
    public ResettableCollection<ReviewItemViewModel> VisibleItems { get; } = new();
    public IReadOnlyList<ReviewSort> SortOptions { get; } = [ReviewSort.Size, ReviewSort.Name, ReviewSort.Date];

    /// <summary>Raised whenever any item's selection changes (once per bulk change).</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Wired by the owner (the module flow): footer button and back arrow.</summary>
    public Func<Task>? RunHandler { get; set; }
    public Action? BackHandler { get; set; }

    [ObservableProperty] public partial ReviewCategoryViewModel? SelectedCategory { get; set; }
    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial ReviewSort Sort { get; set; } = ReviewSort.Size;

    partial void OnSelectedCategoryChanged(ReviewCategoryViewModel? value) => RebuildVisible();
    partial void OnSearchTextChanged(string value) => ScheduleSearch();
    partial void OnSortChanged(ReviewSort value) => RebuildVisible();

    /// <summary>How long search waits after the last keystroke before it filters (POLISH_PLAN Phase 2). Zero filters
    /// on every change.</summary>
    public TimeSpan SearchDelay { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>The wait itself; tests swap in one they release by hand.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

    private CancellationTokenSource? _pendingSearch;

    /// <summary>True while a search is waiting for typing to stop.</summary>
    public bool IsSearchPending => _pendingSearch is not null;

    private async void ScheduleSearch()
    {
        CancelPendingSearch();
        if (SearchDelay <= TimeSpan.Zero)
        {
            RebuildVisible();
            return;
        }
        var cts = new CancellationTokenSource();
        _pendingSearch = cts;
        try
        {
            await Delay(SearchDelay, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cts.IsCancellationRequested || !ReferenceEquals(_pendingSearch, cts)) return;
        RebuildVisible();
    }

    /// <summary>Filters now if a search is waiting (Enter in the search box).</summary>
    public void FlushSearch()
    {
        if (_pendingSearch is null) return;
        RebuildVisible();
    }

    private void CancelPendingSearch()
    {
        var cts = _pendingSearch;
        _pendingSearch = null;
        if (cts is null) return;
        cts.Cancel();
        cts.Dispose();
    }

    public IEnumerable<ReviewItemViewModel> AllItems => Categories.SelectMany(c => c.Items);
    public int SelectedCount => AllItems.Count(i => i.IsSelected);
    public long TotalSelectedBytes => AllItems.Where(i => i.IsSelected).Sum(i => i.SizeBytes);
    public string TotalSelectedText => Format.Bytes(TotalSelectedBytes);
    public bool HasSelection => SelectedCount > 0;
    /// <summary>"Clean 4.21 GB" or "Remove 3 items" when the items have no size.</summary>
    public string FooterText => FooterOverride ?? (TotalSelectedBytes > 0
        ? L.T("ReviewFooterBytes", FooterLabel, TotalSelectedText)
        : SelectedCount > 0 ? L.Plural("ReviewFooterItems", SelectedCount, FooterLabel) : FooterLabel);

    /// <summary>Tri-state over everything: true all, false none, null some.</summary>
    public bool? AllChecked
    {
        get
        {
            int total = AllItems.Count(i => i.CanRemove);
            if (total == 0) return false;
            int n = SelectedCount;
            return n == 0 ? false : n == total ? true : null;
        }
        set => SetAll(value ?? true);
    }

    public IReadOnlyCollection<string> SelectedIds() => AllItems.Where(i => i.IsSelected).Select(i => i.Id).ToList();

    public IEnumerable<ReviewCategoryViewModel> CategoriesForCard(string cardKey) => Categories.Where(c => c.CardKey == cardKey);

    public void SelectCardCategory(string cardKey)
    {
        var c = Categories.FirstOrDefault(x => x.CardKey == cardKey);
        if (c is not null) SelectedCategory = c;
    }

    public void SetAll(bool selected)
    {
        _bulk = true;
        try { foreach (var c in Categories) c.SetAll(selected); }
        finally { _bulk = false; }
        OnSelectionChanged();
    }

    /// <summary>Drops items (after they were removed) and refreshes totals.</summary>
    public void RemoveItems(IReadOnlyCollection<string> ids)
    {
        var set = ids.ToHashSet();
        var keep = Categories.Select(c => c.Model with { Items = c.Model.Items.Where(i => !set.Contains(i.Id)).ToList() }).ToList();
        var selectedId = SelectedCategory?.Id;
        var now = _now;
        var oldSelections = AllItems.ToDictionary(i => i.Id, i => i.IsSelected);
        Categories.Clear();
        foreach (var c in keep.Where(c => c.Items.Count > 0))
        {
            var vm = new ReviewCategoryViewModel(c with { Items = c.Items.Select(i => i with { Selected = oldSelections.GetValueOrDefault(i.Id, i.Selected) }).ToList() }, this, now);
            Categories.Add(vm);
        }
        SelectedCategory = Categories.FirstOrDefault(c => c.Id == selectedId) ?? Categories.FirstOrDefault();
        RebuildVisible();
        OnSelectionChanged();
    }

    [RelayCommand]
    private void SelectAll() => SetAll(true);

    [RelayCommand]
    private void SelectNone() => SetAll(false);

    [RelayCommand]
    private void ToggleAll() => SetAll(AllChecked != true);

    [RelayCommand]
    private void ChangeSort(ReviewSort sort) => Sort = sort;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task RunAsync() => RunHandler?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private void Back() => BackHandler?.Invoke();

    internal void OnSelectionChanged()
    {
        if (_bulk) return;
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(TotalSelectedBytes));
        OnPropertyChanged(nameof(TotalSelectedText));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(FooterText));
        OnPropertyChanged(nameof(AllChecked));
        RunCommand.NotifyCanExecuteChanged();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildVisible()
    {
        // Whatever triggered this, it uses the current search text: a waiting search has nothing left to do.
        CancelPendingSearch();
        if (SelectedCategory is null)
        {
            VisibleItems.ReplaceAll(Array.Empty<ReviewItemViewModel>());
            return;
        }
        IEnumerable<ReviewItemViewModel> q = SelectedCategory.Items;
        var s = SearchText.Trim();
        if (s.Length > 0)
            q = q.Where(i => i.Name.Contains(s, StringComparison.OrdinalIgnoreCase)
                          || (i.Detail?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false));
        q = Sort switch
        {
            ReviewSort.Name => q.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
            ReviewSort.Date => q.OrderByDescending(i => i.Model.Date ?? DateTimeOffset.MinValue),
            _ => q.OrderByDescending(i => i.SizeBytes).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
        };
        VisibleItems.ReplaceAll(q);
    }
}

/// <summary>An ObservableCollection that can swap all of its items with a single Reset notification.</summary>
public sealed class ResettableCollection<T> : ObservableCollection<T>
{
    /// <summary>Replaces the contents with <paramref name="items"/>: one Count change and one Reset.</summary>
    public void ReplaceAll(IEnumerable<T> items)
    {
        CheckReentrancy();
        var list = items.ToList();
        Items.Clear();
        foreach (var i in list) Items.Add(i);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
