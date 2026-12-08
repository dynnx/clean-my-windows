using System.Collections.ObjectModel;
using System.Text;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.Presentation.ViewModels;
using Microsoft.Windows.Storage.Pickers;
using Windows.Foundation;

namespace Spruce.App.Controls;

/// <summary>
/// Tweaks' review (the same two-column glass panel as <see cref="ReviewPane"/>): Back, the title, Expert mode and the
/// Recommended / All / Changed filter on top; the settings groups on the left (colour tile, name, subtitle, "n of m"
/// changes); the selected group's switches on the right with search; and a footer with the pending changes, Discard
/// and "Apply n". Both lists are virtualizing ItemsRepeaters: Up/Down move through a list, Space flips the focused
/// setting, Ctrl+F goes to the search box.
/// </summary>
public sealed partial class TweakReviewPane : UserControl
{
    private readonly TweaksViewModel _vm;
    private readonly Binder _binder = new();
    private readonly ResettableCollection<object> _rows = new();

    public TweakReviewPane(TweaksViewModel vm)
    {
        _vm = vm;
        var root = Ui.Rows(Ui.Auto, Ui.Star(), Ui.Auto);
        root.RowSpacing = 12;
        root.Children.Add(BuildHeader().At(0));

        var body = Ui.Columns(Ui.Star(2), Ui.Star(3));
        body.ColumnDefinitions[0].MaxWidth = 340;
        body.Children.Add(BuildCategories().At(0, 0));
        body.Children.Add(BuildItems().At(0, 1));
        body.CornerRadius = new CornerRadius(17);
        var panel = new Border
        {
            Child = body,
            Background = HighContrast.IsOn ? HighContrast.Window : Ui.White(0.10),
            BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(0.14),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
        };
        root.Children.Add(panel.At(1));
        root.Children.Add(BuildFooter().At(2));

        root.Margin = new Thickness(28, 4, 28, 16);
        Content = root;
    }

    public TweaksViewModel ViewModel => _vm;

    // ---------------- header ----------------

    private Grid BuildHeader()
    {
        var back = Ui.Pill(Loc.T("Back"), PillKind.Secondary, _vm.CloseReviewCommand, "chevL", height: 34);
        var title = new TextBlock { Text = _vm.Descriptor.Title, FontSize = 24, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Display, Foreground = Ui.White(1), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

        // Expert mode: turning it on asks first (the page's confirmation sheet); the switch follows the setting.
        var expertLabel = Ui.Text(Loc.T("ExpertMode"), 13.5, 0.85);
        expertLabel.VerticalAlignment = VerticalAlignment.Center;
        var expert = Ui.Switch(Loc.T("ExpertMode"));
        bool sync = false;
        expert.Toggled += (_, _) =>
        {
            if (sync || expert.IsOn == _vm.ExpertMode) return;
            _vm.ToggleExpertModeCommand.Execute(null);
            Resync();
        };
        void Resync()
        {
            sync = true;
            expert.IsOn = _vm.ExpertMode;
            sync = false;
        }
        _binder.On(_vm, [nameof(TweaksViewModel.ExpertMode), nameof(TweaksViewModel.IsExpertConfirmOpen)], Resync);
        var expertRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        expertRow.Children.Add(expertLabel);
        expertRow.Children.Add(expert);

        var filter = new Segmented { VerticalAlignment = VerticalAlignment.Center };
        filter.SetItems(new[]
        {
            (nameof(TweakFilter.Recommended), Loc.T("FilterRecommended")),
            (nameof(TweakFilter.All), Loc.T("FilterAll")),
            (nameof(TweakFilter.Changed), Loc.T("FilterChanged")),
        });
        filter.SelectionChanged += (_, key) =>
        {
            if (Enum.TryParse<TweakFilter>(key, out var f) && f != _vm.Filter) _vm.Filter = f;
        };
        _binder.On(_vm, nameof(TweaksViewModel.Filter), () => filter.Select(_vm.Filter.ToString()));

        var head = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto, Ui.Auto);
        head.ColumnSpacing = 16;
        head.Children.Add(back.At(0, 0));
        head.Children.Add(title.At(0, 1));
        head.Children.Add(expertRow.At(0, 2));
        head.Children.Add(filter.At(0, 3));
        // The smallest window keeps the switch and drops its label.
        head.SizeChanged += (_, e) => expertLabel.Visibility = Ui.Show(e.NewSize.Width >= 640);
        return head;
    }

    // ---------------- left: groups ----------------

    private Grid BuildCategories()
    {
        var factory = RowFactory.For<CategoryRow, TweakCategoryViewModel>(() => new CategoryRow(_vm), (row, cat, b) => row.Bind(cat, b));
        var (scroller, _) = RowFactory.List(factory, _vm.Categories, 2, new Thickness(8, 8, 8, 8));
        AutomationProperties.SetName((FrameworkElement)scroller.Content, Loc.T("A11yCategories"));
        factory.SelectAll = () => { }; // nothing to tick in this list

        // "3 Expert settings are hidden": a quiet row under the list that turns Expert mode on (it asks first).
        var hiddenText = Ui.Text("", 12.5, 0.72);
        hiddenText.TextWrapping = TextWrapping.WrapWholeWords;
        hiddenText.TextTrimming = TextTrimming.None;
        hiddenText.VerticalAlignment = VerticalAlignment.Center;
        var hiddenRow = Ui.Columns(Ui.Auto, Ui.Star());
        hiddenRow.ColumnSpacing = 10;
        hiddenRow.Padding = new Thickness(10, 8, 10, 8);
        hiddenRow.Children.Add(Icons.Create("lock", 15, Ui.White(0.7)).At(0, 0));
        hiddenRow.Children.Add(hiddenText.At(0, 1));
        var hidden = Ui.Plain(hiddenRow, radius: 10);
        hidden.HorizontalAlignment = HorizontalAlignment.Stretch;
        hidden.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        hidden.Margin = new Thickness(8, 0, 8, 10);
        hidden.Click += (_, _) => { if (!_vm.ExpertMode) _vm.ToggleExpertModeCommand.Execute(null); };
        _binder.On(_vm, nameof(TweaksViewModel.HiddenExpertCount), () =>
        {
            hiddenText.Text = Loc.F("HiddenExpert", _vm.HiddenExpertCount);
            AutomationProperties.SetName(hidden, hiddenText.Text);
            hidden.Visibility = Ui.Show(_vm.HiddenExpertCount > 0);
        });

        var g = Ui.Rows(Ui.Star(), Ui.Auto);
        g.Children.Add(scroller.At(0));
        g.Children.Add(hidden.At(1));
        g.Children.Add(new Rectangle { Width = 1, Fill = Ui.White(0.12), HorizontalAlignment = HorizontalAlignment.Right }.At(0, 0, rowSpan: 2));
        return g;
    }

    // ---------------- right: the switches ----------------

    private Grid BuildItems()
    {
        var g = Ui.Rows(Ui.Auto, Ui.Star());
        // The group name and its note wrap instead of being cut; the search box keeps to the top right.
        var name = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), TextWrapping = TextWrapping.WrapWholeWords };
        var note = new TextBlock { FontSize = 13, Foreground = Ui.White(0.72), TextWrapping = TextWrapping.WrapWholeWords, MaxLines = 3 };
        var titles = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(name);
        titles.Children.Add(note);
        var search = Ui.SearchBox(Loc.T("SearchTweaks"), 200);
        var setSearch = Ui.TwoWay(search, v => _vm.SearchText = v);
        var head = Ui.Columns(Ui.Star(), Ui.Auto);
        head.ColumnSpacing = 10;
        head.Padding = new Thickness(22, 18, 18, 10);
        head.Children.Add(titles.At(0, 0));
        search.VerticalAlignment = VerticalAlignment.Top;
        head.Children.Add(search.At(0, 1));
        // Narrow panes give the title room: the search box shrinks first.
        head.SizeChanged += (_, e) => search.Width = Math.Clamp(e.NewSize.Width * 0.42, 140, 220);
        g.Children.Add(head.At(0));

        var factory = new RowFactory(() => new TweakRow(), (el, data, b) => ((TweakRow)el).Bind(data, b));
        factory.SearchBox = search;
        factory.SelectAll = () => { }; // switches are changed one by one
        var (scroller, _) = RowFactory.List(factory, _rows, 2, new Thickness(8, 0, 8, 12));
        AutomationProperties.SetName((FrameworkElement)scroller.Content, Loc.T("A11ySettings"));
        var empty = Ui.Text(Loc.T("NoTweaksMatch"), 14, 0.6);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        var listHost = new Grid();
        listHost.Children.Add(scroller);
        listHost.Children.Add(empty);
        g.Children.Add(listHost.At(1));

        _binder.On(_vm, [nameof(TweaksViewModel.ListTitle), nameof(TweaksViewModel.ListNote)], () =>
        {
            name.Text = _vm.ListTitle;
            note.Text = _vm.ListNote;
        });
        _binder.On(_vm, nameof(TweaksViewModel.SearchText), () => setSearch(_vm.SearchText));
        _binder.OnCollection(_vm.Groups, () =>
        {
            // One group: just its rows. Several (search, or no group picked): a small heading over each.
            // One Reset for the whole list (not a Clear and an Add per row).
            var rows = new List<object>();
            bool headings = _vm.Groups.Count > 1;
            foreach (var grp in _vm.Groups)
            {
                if (headings) rows.Add(grp.Name);
                foreach (var t in grp.Items) rows.Add(t);
            }
            _rows.ReplaceAll(rows);
            empty.Visibility = Ui.Show(_rows.Count == 0);
            scroller.ChangeView(null, 0, null, disableAnimation: true);
        });
        return g;
    }

    // ---------------- settings file ----------------

    private async Task SaveProfileAsync()
    {
        try
        {
            var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
            {
                SuggestedFileName = Loc.T("TweaksProfileSaveTitle"),
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            };
            picker.FileTypeChoices.Add(Loc.T("TweaksProfileSaveTitle"), new List<string> { Spruce.Presentation.Infrastructure.TweakProfile.Extension });
            var picked = await picker.PickSaveFileAsync();
            if (picked is null || string.IsNullOrEmpty(picked.Path)) return;
            var text = _vm.SaveProfile(Spruce.App.Diagnostics.AppInfo.Version);
            await Task.Run(() => File.WriteAllText(picked.Path, text, new UTF8Encoding(false)));
            _vm.ProfileSaved(System.IO.Path.GetFileName(picked.Path));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            CrashLog.Write("tweaks-profile-save", e);
            _vm.ProfileFailed(saving: true);
        }
    }

    private async Task LoadProfileAsync()
    {
        try
        {
            var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            };
            picker.FileTypeFilter.Add(Spruce.Presentation.Infrastructure.TweakProfile.Extension);
            var picked = await picker.PickSingleFileAsync();
            if (picked is null || string.IsNullOrEmpty(picked.Path)) return;
            var text = await Task.Run(() =>
            {
                var info = new FileInfo(picked.Path);
                return info.Length > Spruce.Presentation.Infrastructure.TweakProfile.MaxBytes ? "" : File.ReadAllText(picked.Path);
            });
            _vm.LoadProfile(text);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            CrashLog.Write("tweaks-profile-load", e);
            _vm.ProfileFailed(saving: false);
        }
    }

    // ---------------- footer ----------------

    private Grid BuildFooter()
    {
        var summary = new TextBlock { FontSize = 13.5, Foreground = Ui.White(0.92), TextTrimming = TextTrimming.CharacterEllipsis };
        var detail = new TextBlock { FontSize = 12, Foreground = Ui.White(Ui.SmallTextMinOpacity), TextTrimming = TextTrimming.CharacterEllipsis };
        var info = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        info.Children.Add(summary);
        info.Children.Add(detail);
        var discard = Ui.Pill(Loc.T("Discard"), PillKind.Ghost, _vm.DiscardCommand, height: 40);
        discard.VerticalAlignment = VerticalAlignment.Center;
        // Settings file: save every switch to a file, or stage another PC's file for review.
        var fileMenu = new MenuFlyout();
        var saveItem = new MenuFlyoutItem { Text = Loc.T("TweaksProfileSave") };
        saveItem.Click += async (_, _) => await SaveProfileAsync();
        var loadItem = new MenuFlyoutItem { Text = Loc.T("TweaksProfileLoad") };
        loadItem.Click += async (_, _) => await LoadProfileAsync();
        fileMenu.Items.Add(saveItem);
        fileMenu.Items.Add(loadItem);
        var file = Ui.Pill(Loc.T("TweaksProfileMenu"), PillKind.Ghost, null, height: 40);
        file.Flyout = fileMenu;
        file.VerticalAlignment = VerticalAlignment.Center;
        var apply = Ui.Pill(_vm.ApplyLabel, PillKind.White, _vm.StartApplyCommand, "check", height: 44);
        apply.Padding = new Thickness(20, 0, 24, 0);
        apply.VerticalAlignment = VerticalAlignment.Center;
        var footer = Ui.Columns(Ui.Star(), Ui.Auto, Ui.Auto, Ui.Auto);
        footer.ColumnSpacing = 12;
        footer.MinHeight = 48;
        footer.Children.Add(info.At(0, 0));
        footer.Children.Add(file.At(0, 1));
        footer.Children.Add(discard.At(0, 2));
        footer.Children.Add(apply.At(0, 3));
        // The smallest window keeps Discard and Apply.
        footer.SizeChanged += (_, e) => file.Visibility = Ui.Show(e.NewSize.Width >= 560);

        _binder.On(_vm, [nameof(TweaksViewModel.PendingCount), nameof(TweaksViewModel.ApplyLabel), nameof(TweaksViewModel.IsApplying)], () =>
        {
            summary.Text = _vm.PendingText;
            var restart = _vm.PendingChanges.Any(t => t.RequiresRestart);
            detail.Text = restart ? Loc.T("NeedsRestart") : Loc.T("TweaksSentence");
            Ui.SetPillLabel(apply, _vm.ApplyLabel);
            apply.IsEnabled = _vm.HasPending && !_vm.IsApplying;
        });
        return footer;
    }

    /// <summary>A coloured tile with a white line glyph (each settings group has its own hue, as in Windows Settings).</summary>
    internal static Border HueTile(string icon, string hue, double size = 30, double glyph = 17)
    {
        var c = Ui.Hex(hue);
        var mark = Icons.Create(icon, glyph, Ui.White(1), 1.8);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.27),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1),
                GradientStops =
                {
                    new GradientStop { Color = Ui.Mix(c, Colors.White, 0.18), Offset = 0 },
                    new GradientStop { Color = Ui.Mix(c, Colors.Black, 0.12), Offset = 1 },
                },
            },
            BorderBrush = Ui.White(0.22),
            BorderThickness = new Thickness(1),
            Child = mark,
        };
    }

    /// <summary>Left column row: colour tile, name + subtitle, "n of m" (pending changes of settings).</summary>
    private sealed partial class CategoryRow : UserControl, IListRow
    {
        private readonly TweaksViewModel _owner;
        private readonly Grid _tileHost = new() { Width = 30, Height = 30 };
        private readonly TextBlock _name = Ui.Text("", 13.5, 1, semibold: true);
        private readonly TextBlock _note = Ui.Text("", 11.5, 0.62);
        private readonly TextBlock _count = Ui.Text("", 12.5, 0.85, semibold: true);
        private readonly Button _button;
        private TweakCategoryViewModel? _cat;

        public CategoryRow(TweaksViewModel owner)
        {
            _owner = owner;
            var texts = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(_name);
            texts.Children.Add(_note);
            _count.VerticalAlignment = VerticalAlignment.Center;
            var row = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
            row.ColumnSpacing = 10;
            row.MinHeight = 46;
            row.Padding = new Thickness(6, 6, 10, 6);
            row.Children.Add(_tileHost.At(0, 0));
            row.Children.Add(texts.At(0, 1));
            row.Children.Add(_count.At(0, 2));
            _button = Ui.Plain(row, radius: 10);
            _button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _button.Click += (_, _) =>
            {
                if (_cat is null) return;
                _owner.SearchText = "";
                _owner.SelectedGroup = _cat.Name;
            };
            Content = _button;
        }

        public string AccessibleName => _cat is null ? "" : $"{_cat.Name}, {_count.Text}";
        public ToggleState? CheckState => null;
        public string? BlockedReason => null;

        /// <summary>The picked group is the list's selection (none while searching).</summary>
        public bool? IsCurrent => _cat is not null && _owner.SelectedGroup == _cat.Name && _owner.SearchText.Trim().Length == 0;

        public bool Toggle() => Invoke();

        public bool Invoke()
        {
            if (_cat is null) return false;
            _owner.SearchText = "";
            _owner.SelectedGroup = _cat.Name;
            return true;
        }

        public void Bind(TweakCategoryViewModel cat, Binder b)
        {
            _cat = cat;
            _name.Text = cat.Name;
            _note.Text = cat.Subtitle;
            _tileHost.Children.Clear();
            _tileHost.Children.Add(HueTile(cat.IconKey, cat.Hue));
            AutomationProperties.SetName(_button, cat.Name);
            b.On(cat, nameof(TweakCategoryViewModel.CountText), () =>
            {
                _count.Text = Loc.F("CountOfTotal", cat.Pending, cat.Total);
                _count.Opacity = cat.Pending > 0 ? 1 : 0.7;
            });
            b.On(_owner, [nameof(TweaksViewModel.SelectedGroup), nameof(TweaksViewModel.SearchText)], () =>
            {
                var on = _owner.SelectedGroup == cat.Name && _owner.SearchText.Trim().Length == 0;
                Ui.Style(_button, on ? Ui.White(0.16) : Ui.Transparent, on ? Ui.White(0.2) : Ui.White(0.08), Ui.White(0.06), Ui.White(1), Ui.Transparent);
                RowHost.NotifyChanged(this); // Narrator: "selected"
            });
        }
    }

    /// <summary>Right column row: a group heading (search results), or a setting: glass tile, name + description
    /// (+ the red Expert warning), chips (Moderate / Expert, Restart, Pending) and the switch. A pending row is
    /// lifted and marked on its left edge.</summary>
    private sealed partial class TweakRow : UserControl, IListRow
    {
        private readonly TextBlock _heading = Ui.Text("", 12.5, 0.7, semibold: true);
        private readonly Grid _row;
        private readonly Border _mark = new() { Width = 3, CornerRadius = new CornerRadius(0, 3, 3, 0), Background = Ui.Warn, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 12) };
        private readonly Grid _tileHost = new() { Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _name = Ui.Text("", 13.5, 1, semibold: true);
        private readonly TextBlock _desc = Ui.Text("", 12, 0.66);
        private readonly TextBlock _warn = Ui.Text("", 12, 1);
        /// <summary>"Couldn't read this setting on this PC": its switch is off and can't be changed.</summary>
        private readonly TextBlock _note = Ui.Text("", 12, 0.66);
        private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        private readonly ToggleSwitch _switch = Ui.Switch();
        private readonly Grid _root = new();
        private bool _hover;
        private TweakItemViewModel? _item;

        public TweakRow()
        {
            _heading.Margin = new Thickness(10, 12, 0, 4);
            _desc.TextWrapping = TextWrapping.WrapWholeWords;
            _desc.TextTrimming = TextTrimming.CharacterEllipsis;
            _desc.MaxLines = 2;
            _warn.Foreground = Ui.Danger;
            _warn.TextWrapping = TextWrapping.WrapWholeWords;
            _warn.TextTrimming = TextTrimming.None;
            _note.TextWrapping = TextWrapping.WrapWholeWords;
            var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(_name);
            texts.Children.Add(_desc);
            texts.Children.Add(_warn);
            texts.Children.Add(_note);
            _switch.Margin = new Thickness(4, 0, -6, 0);
            _row = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto, Ui.Auto);
            _row.ColumnSpacing = 12;
            _row.MinHeight = 52;
            _row.Padding = new Thickness(10, 8, 12, 8);
            _row.CornerRadius = new CornerRadius(10);
            _row.Children.Add(_tileHost.At(0, 0));
            _row.Children.Add(texts.At(0, 1));
            _row.Children.Add(_chips.At(0, 2));
            _row.Children.Add(_switch.At(0, 3));
            _row.PointerEntered += (_, _) => { _hover = true; Paint(); };
            _row.PointerExited += (_, _) => { _hover = false; Paint(); };
            _root.Children.Add(_heading);
            _root.Children.Add(_row);
            _root.Children.Add(_mark);
            Content = _root;
        }

        public string AccessibleName => _item is null ? _heading.Text
            : string.Join(", ", new[] { _item.Name, _item.IsPending ? Loc.T("Pending") : null, _item.Description }.Where(t => !string.IsNullOrEmpty(t)));

        public ToggleState? CheckState => _item is null ? null : _switch.IsOn ? ToggleState.On : ToggleState.Off;

        /// <summary>A setting that couldn't be read: its switch can't be changed, and Narrator says why.</summary>
        public string? BlockedReason => _item?.UnreadNote;

        public bool? IsCurrent => null;

        public bool Toggle()
        {
            if (_item is null) return false;
            if (_switch.IsEnabled) _switch.IsOn = !_switch.IsOn;
            return true;
        }

        public bool Invoke() => Toggle();

        private void Paint()
        {
            var pending = _item?.IsPending == true;
            _row.Background = pending ? Ui.White(_hover ? 0.13 : 0.09) : _hover ? Ui.White(0.06) : Ui.Transparent;
        }

        public void Bind(object data, Binder b)
        {
            if (data is string group)
            {
                _item = null;
                _heading.Text = group;
                _heading.Visibility = Visibility.Visible;
                _row.Visibility = Visibility.Collapsed;
                _mark.Visibility = Visibility.Collapsed;
                return;
            }
            if (data is not TweakItemViewModel t) return;
            _item = t;
            _heading.Visibility = Visibility.Collapsed;
            _row.Visibility = Visibility.Visible;
            _name.Text = t.Name;
            _desc.Text = t.Description;
            ToolTipService.SetToolTip(_desc, t.Description);
            _warn.Text = t.Warning ?? "";
            _warn.Visibility = Ui.Show(t.IsExpert && !string.IsNullOrEmpty(t.Warning));
            _note.Text = t.UnreadNote ?? "";
            _note.Visibility = Ui.Show(t.UnreadNote is not null);
            _tileHost.Children.Clear();
            _tileHost.Children.Add(Ui.IconTile(t.IconKey, 30, 16, 0.12, 8));
            _chips.Children.Clear();
            if (t.IsExpert) _chips.Children.Add(Ui.Badge(Loc.T("Expert"), "expert"));
            else if (t.IsModerate) _chips.Children.Add(Ui.Badge(Loc.T("Moderate"), "moderate"));
            if (t.RequiresRestart) _chips.Children.Add(Ui.Badge(Loc.T("Restart")));
            var pending = Ui.Badge(Loc.T("Pending"), "warn");
            _chips.Children.Add(pending);
            AutomationProperties.SetName(_switch, t.Name);
            BindSwitch(b, t);
            b.On(t, [nameof(TweakItemViewModel.IsPending), nameof(TweakItemViewModel.CanChange)], () =>
            {
                pending.Visibility = Ui.Show(t.IsPending);
                _mark.Visibility = Ui.Show(t.IsPending);
                _switch.IsEnabled = t.CanChange;
                AutomationProperties.SetItemStatus(_switch, t.IsPending ? Loc.T("Pending") : "");
                RowHost.NotifyChanged(this);
                Paint();
            });
        }

        private void BindSwitch(Binder b, TweakItemViewModel t)
        {
            bool sync = false;
            RoutedEventHandler h = (_, _) => { if (!sync && _switch.IsOn != t.IsOn) t.IsOn = _switch.IsOn; };
            b.Hook(() => _switch.Toggled += h, () => _switch.Toggled -= h);
            b.On(t, nameof(TweakItemViewModel.IsOn), () =>
            {
                sync = true;
                _switch.IsOn = t.IsOn;
                sync = false;
            });
        }
    }
}
