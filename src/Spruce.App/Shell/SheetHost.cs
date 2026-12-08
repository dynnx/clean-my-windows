using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Infrastructure;
using Windows.System;

namespace Spruce.App.Shell;

/// <summary>
/// Modal sheets over the whole window (Settings, onboarding, the holiday greeting, confirmations): the window dims,
/// the panel fades and slides in (180 ms) and back out on close. No native dialogs. Esc closes the top sheet when it
/// may be dismissed. Focus moves into the sheet on open (the safe button of a confirmation: Cancel when it's
/// destructive), Tab and Shift+Tab stay inside it, and focus goes back where it was when the sheet closes
/// (POLISH_PLAN 1.10). Panels are kept inside the window: never taller or wider than the host minus a margin.
/// </summary>
public sealed partial class SheetHost : Grid
{
    private const int AnimMs = 180;
    private const float SlideDy = 12;
    private const double EdgeMargin = 16;

    /// <summary>The element that should take focus when a panel opens (a confirmation's safe button).</summary>
    private static readonly ConditionalWeakTable<FrameworkElement, Control> InitialFocus = new();

    private readonly Grid _dim = new() { Background = Ui.Black(0.5) };
    /// <summary>The dim is shown or fading in. False while hidden or fading out, so a sheet opened while the last one is
    /// still closing (Settings › Show welcome) brings the dim back instead of leaving the window undimmed.</summary>
    private bool _dimShown;
    private readonly List<Entry> _stack = [];
    /// <summary>Panels fading out: still children until their animation ends, unless they are opened again.</summary>
    private readonly Dictionary<FrameworkElement, int> _leaving = [];
    private int _generation;

    private sealed record Entry(FrameworkElement Panel, bool Dismissable, Action? OnDismiss, WeakReference<Control>? ReturnFocus);

    private readonly Func<ModulePalette?> _palette;

    /// <param name="palette">The current module's colours, which tint every panel (<see cref="Panel"/>).</param>
    public SheetHost(Func<ModulePalette?> palette)
    {
        _palette = palette;
        Visibility = Visibility.Collapsed;
        Children.Add(_dim);
        _dim.Tapped += (_, _) => DismissTop();
        SizeChanged += (_, _) => { foreach (var e in _stack) Fit(e.Panel); };
        // Tab stays in the top sheet: the panel cycles (KeyboardNavigationMode.Cycle); this catches focus that has
        // escaped anyway (e.g. a click on the dimmed window) and brings it back.
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public bool IsOpen => _stack.Count > 0;

    /// <summary>Marks the control a sheet focuses first when it opens.</summary>
    public static void SetInitialFocus(FrameworkElement panel, Control target) => InitialFocus.AddOrUpdate(panel, target);

    public void Open(FrameworkElement panel, bool dismissable = true, Action? onDismiss = null)
    {
        if (_stack.Any(s => s.Panel == panel)) return;
        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.VerticalAlignment = VerticalAlignment.Center;
        panel.TabFocusNavigation = KeyboardNavigationMode.Cycle;
        Fit(panel);

        var returnTo = XamlRoot is { } root && FocusManager.GetFocusedElement(root) is Control c && !IsInside(c, this) ? new WeakReference<Control>(c) : null;
        _stack.Add(new Entry(panel, dismissable, onDismiss, returnTo));
        if (!_leaving.Remove(panel)) Children.Add(panel);
        bool wasHidden = Visibility == Visibility.Collapsed;
        Visibility = Visibility.Visible;
        if (!_dimShown)
        {
            // From hidden: fade in from nothing. Mid fade-out: pick up about where it is, no flash to clear.
            Motion.Fade(_dim, wasHidden ? 0 : 0.5f, 1, AnimMs);
            _dimShown = true;
        }
        Motion.SlideIn(panel, SlideDy, AnimMs);
        FocusInto(panel);
    }

    public void Close(FrameworkElement panel)
    {
        var i = _stack.FindIndex(s => s.Panel == panel);
        if (i < 0) return;
        var entry = _stack[i];
        _stack.RemoveAt(i);
        bool last = _stack.Count == 0;

        // Fade and slide out, then take the panel away (unless it was opened again meanwhile).
        var gen = ++_generation;
        _leaving[panel] = gen;
        SlideOut(panel, SlideDy, AnimMs);
        if (last)
        {
            Motion.Fade(_dim, 1, 0, AnimMs);
            _dimShown = false;
        }
        Motion.After(AnimMs + 20, () =>
        {
            if (_leaving.TryGetValue(panel, out var g) && g == gen)
            {
                _leaving.Remove(panel);
                Children.Remove(panel);
                Motion.StopOpacity(panel);
            }
            if (_stack.Count == 0 && _leaving.Count == 0) Visibility = Visibility.Collapsed;
        });

        // Focus back where it was: the opener, else the sheet below.
        if (entry.ReturnFocus is { } wr && wr.TryGetTarget(out var target) && target.XamlRoot is not null && target.IsEnabled)
            target.Focus(FocusState.Programmatic);
        else if (!last)
            FocusInto(_stack[^1].Panel);
    }

    /// <summary>Esc / click outside: asks the top sheet's owner to close it (so its view-model stays in step).</summary>
    public bool DismissTop()
    {
        if (_stack.Count == 0) return false;
        var top = _stack[^1];
        if (!top.Dismissable) return true;
        if (top.OnDismiss is not null) top.OnDismiss();
        else Close(top.Panel);
        return true;
    }

    /// <summary>Opens/closes <paramref name="build"/>'s sheet whenever a bool on the view-model flips.</summary>
    public void BindSheet(Binder binder, INotifyPropertyChanged vm, string property, Func<bool> isOpen, Func<FrameworkElement> build, Action dismiss)
    {
        FrameworkElement? panel = null;
        binder.On(vm, property, () =>
        {
            if (isOpen())
            {
                panel ??= build();
                Open(panel, true, dismiss);
            }
            else if (panel is not null)
            {
                Close(panel);
            }
        });
    }

    // ---------------- focus ----------------

    private void FocusInto(FrameworkElement panel)
    {
        // After layout, so the panel's controls exist and can take focus.
        Motion.After(1, () =>
        {
            if (!_stack.Any(s => s.Panel == panel)) return;
            if (InitialFocus.TryGetValue(panel, out var target) && target.Focus(FocusState.Programmatic)) return;
            if (FocusManager.FindFirstFocusableElement(panel) is Control first && first.Focus(FocusState.Programmatic)) return;
            if (panel is Control c) c.Focus(FocusState.Programmatic);
        });
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Tab || _stack.Count == 0 || XamlRoot is null) return;
        var top = _stack[^1].Panel;
        var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        if (focused is not null && IsInside(focused, top)) return; // the panel's own Cycle mode handles it
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);
        var target = shift ? FocusManager.FindLastFocusableElement(top) : FocusManager.FindFirstFocusableElement(top);
        if (target is Control c && c.Focus(FocusState.Keyboard)) e.Handled = true;
    }

    /// <summary>Fades out and moves down by <paramref name="dy"/> (Reduce motion: fade only). The opposite of Motion.SlideIn.</summary>
    private static void SlideOut(UIElement e, float dy, int ms)
    {
        Motion.Fade(e, 1, 0, ms);
        if (Motion.Reduced) return;
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(e, true);
        var visual = Motion.V(e);
        var c = visual.Compositor;
        var a = c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(0, System.Numerics.Vector3.Zero);
        a.InsertKeyFrame(1, new System.Numerics.Vector3(0, dy, 0), c.CreateCubicBezierEasingFunction(new System.Numerics.Vector2(0.4f, 0f), new System.Numerics.Vector2(1f, 1f)));
        a.Duration = TimeSpan.FromMilliseconds(ms);
        visual.StartAnimation("Translation", a);
    }

    private static bool IsInside(DependencyObject element, DependencyObject container)
    {
        for (var x = element; x is not null; x = VisualTreeHelper.GetParent(x))
            if (x == container) return true;
        return false;
    }

    /// <summary>Keeps a panel inside the window (1366 × 768 at 125 % leaves about 1090 × 570).</summary>
    private void Fit(FrameworkElement panel)
    {
        if (ActualHeight <= 0 || ActualWidth <= 0) return;
        panel.MaxHeight = Math.Max(200, ActualHeight - 2 * EdgeMargin);
        panel.MaxWidth = Math.Max(320, ActualWidth - 2 * EdgeMargin);
    }

    // ---------------- standard panels ----------------

    /// <summary>Lines a confirmation shows before "…and N more" (the rest are one click away, in the same scrolling list).</summary>
    public const int ConfirmPreviewLines = 12;

    /// <summary>
    /// A standard confirmation panel: title, body, a list of lines, Cancel + a confirm button. The list shows the
    /// first <see cref="ConfirmPreviewLines"/> lines and "…and N more (size)"; clicking that shows every line in the
    /// same list, which scrolls inside a fixed maximum height (POLISH_PLAN 0.11). Sizes are read from a trailing
    /// "(4.2 GB)" on each line. Focus starts on Cancel when <paramref name="danger"/>, else on the confirm button.
    /// </summary>
    public Border Confirm(string title, string body, IEnumerable<string>? lines, string confirmLabel, Action confirm, Action cancel, bool danger = false, string icon = "warn")
    {
        var stack = new StackPanel { Spacing = 12, Width = 440 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        var iconBg = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(12),
            Background = danger ? Ui.Brush("#E5484D", 0.85) : Ui.White(0.16),
            Child = Icons.Create(icon, 22, Ui.White(1)),
        };
        head.Children.Add(iconBg);
        head.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.WrapWholeWords, MaxWidth = 370 });
        stack.Children.Add(head);
        var text = Ui.Text(body, 14, 0.82);
        text.TextWrapping = TextWrapping.WrapWholeWords;
        text.TextTrimming = TextTrimming.None;
        stack.Children.Add(text);
        if (lines is not null)
        {
            var all = lines.ToList();
            if (all.Count > 0) stack.Children.Add(ConfirmList(all, danger));
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var cancelButton = Ui.Pill(Loc.T("Cancel"), PillKind.Secondary);
        cancelButton.Click += (_, _) => cancel();
        var ok = Ui.Pill(confirmLabel, danger ? PillKind.Danger : PillKind.White);
        ok.Click += (_, _) => confirm();
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(ok);
        stack.Children.Add(buttons);
        var panel = Panel(stack);
        SetInitialFocus(panel, danger ? cancelButton : ok);
        return panel;
    }

    private static Border ConfirmList(List<string> all, bool danger)
    {
        var list = new StackPanel { Spacing = 6 };
        void AddLines(IEnumerable<string> lines)
        {
            foreach (var l in lines)
            {
                var t = Ui.Text("•  " + l, 13, danger ? 0.95 : 0.85);
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                ToolTipService.SetToolTip(t, l);
                if (danger) t.Foreground = Ui.Brush("#FFC2C6");
                list.Children.Add(t);
            }
        }
        AddLines(all.Take(ConfirmPreviewLines));
        if (all.Count > ConfirmPreviewLines)
        {
            var rest = all.Skip(ConfirmPreviewLines).ToList();
            var bytes = rest.Sum(l => TrailingSize(l) ?? 0);
            var label = bytes > 0 ? Loc.F("AndNMoreSize", rest.Count, Format.Bytes(bytes)) : Loc.F("AndNMore", rest.Count);
            var more = Ui.Plain(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(0.92), Margin = new Thickness(6, 3, 6, 4) }, radius: 8);
            more.HorizontalAlignment = HorizontalAlignment.Left;
            more.Margin = new Thickness(-6, 0, 0, 0);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more, label + ". " + Loc.T("ShowAll"));
            more.Click += (_, _) =>
            {
                list.Children.Remove(more);
                AddLines(rest);
            };
            list.Children.Add(more);
        }
        var scroller = new ScrollViewer
        {
            Content = list,
            MaxHeight = 232,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 10, 0),
        };
        return new Border { Child = scroller, Background = Ui.Black(0.18), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 4, 10) };
    }

    [GeneratedRegex(@"\((?<n>\d[\d.,]*)\s*(?<u>bytes?|KB|MB|GB|TB)\)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SizeSuffix();

    /// <summary>Bytes in a trailing "(4.2 GB)" (1000-based, as Format.Bytes writes them); null when there is none.</summary>
    internal static long? TrailingSize(string line)
    {
        var m = SizeSuffix().Match(line);
        if (!m.Success) return null;
        var n = m.Groups["n"].Value;
        // "1,204" is thousands; "21,4" is a decimal comma.
        var comma = n.LastIndexOf(',');
        n = comma >= 0 && n.Length - comma - 1 == 3 && !n.Contains('.') ? n.Replace(",", "") : n.Replace(",", ".");
        if (!double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
        double mult = m.Groups["u"].Value.ToUpperInvariant() switch { "KB" => 1e3, "MB" => 1e6, "GB" => 1e9, "TB" => 1e12, _ => 1 };
        return (long)Math.Round(v * mult);
    }

    /// <summary>
    /// The sheet surface: the app's glass over the current module's colours (the field's left tone into its deep
    /// tone, darkened so text reads), a 1 px white rim, radius 18. Used by every sheet.
    /// </summary>
    public Border Panel(UIElement child, double padding = 24)
    {
        var b = new Border
        {
            Child = child,
            BorderBrush = Ui.White(0.14),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(padding),
        };
        Tint(b, _palette());
        return b;
    }

    /// <summary>Paints a sheet surface in <paramref name="palette"/>'s glass (or the neutral dark glass without one).</summary>
    public static void Tint(Border surface, ModulePalette? palette)
    {
        if (palette is null)
        {
            surface.Background = Ui.Brush("#24232B", 0.97);
            return;
        }
        var top = Ui.Mix(Ui.Hex(palette.Left), Microsoft.UI.Colors.Black, 0.52);
        var bottom = Ui.Mix(Ui.Hex(palette.Deep), Microsoft.UI.Colors.Black, 0.38);
        surface.Background = new LinearGradientBrush
        {
            StartPoint = new global::Windows.Foundation.Point(0, 0),
            EndPoint = new global::Windows.Foundation.Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = Ui.WithAlpha(top, 0.97), Offset = 0 },
                new GradientStop { Color = Ui.WithAlpha(bottom, 0.97), Offset = 1 },
            },
        };
    }
}
