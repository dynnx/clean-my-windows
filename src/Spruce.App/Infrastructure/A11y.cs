using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Spruce.App.Infrastructure;

/// <summary>
/// Windows high contrast (POLISH_PLAN Phase 2). While it is on, the backdrop and the glass cards use the system's
/// SystemColor* resources, and gradients, see-through fills, snow and particles are left out. Read once when first
/// asked (the shell builds the backdrop on the UI thread at start-up) and followed afterwards: <see cref="Changed"/>
/// is raised on the UI thread.
/// </summary>
public static class HighContrast
{
    private static AccessibilitySettings? _settings;
    private static DispatcherQueue? _queue;
    private static bool _on, _started;

    /// <summary>Raised on the UI thread when Windows turns high contrast on or off.</summary>
    public static event EventHandler? Changed;

    public static bool IsOn
    {
        get
        {
            Start();
            return _on;
        }
    }

    private static void Start()
    {
        if (_started) return;
        _started = true;
        try
        {
            _queue = DispatcherQueue.GetForCurrentThread();
            _settings = new AccessibilitySettings();
            _on = _settings.HighContrast;
            _settings.HighContrastChanged += (s, _) =>
            {
                bool on;
                try { on = s.HighContrast; }
                catch (Exception) { return; }
                if (_queue is null || _queue.HasThreadAccess) Set(on);
                else _queue.TryEnqueue(() => Set(on));
            };
        }
        catch (Exception)
        {
            _on = false; // no settings object (tests, design time): normal look
        }
    }

    private static void Set(bool on)
    {
        if (on == _on) return;
        _on = on;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static readonly UISettings? UiSettingsObject = TryUiSettings();

    private static UISettings? TryUiSettings()
    {
        try { return new UISettings(); }
        catch (Exception) { return null; }
    }

    /// <summary>A SystemColor* resource (e.g. "SystemColorWindowColor"), else the matching UISettings colour.</summary>
    public static Color SystemColor(string key, UIElementType fallback, Color last)
    {
        try
        {
            if (Application.Current?.Resources is { } r && r.TryGetValue(key, out var v))
            {
                if (v is Color c) return c;
                if (v is SolidColorBrush b) return b.Color;
            }
        }
        catch (Exception)
        {
            // fall through
        }
        try { if (UiSettingsObject is not null) return UiSettingsObject.UIElementColor(fallback); }
        catch (Exception)
        {
            // fall through
        }
        return last;
    }

    public static SolidColorBrush Window => new(SystemColor("SystemColorWindowColor", UIElementType.Window, Colors.Black));
    public static SolidColorBrush WindowText => new(SystemColor("SystemColorWindowTextColor", UIElementType.WindowText, Colors.White));
    public static SolidColorBrush ButtonFace => new(SystemColor("SystemColorButtonFaceColor", UIElementType.ButtonFace, Colors.Black));
    public static SolidColorBrush ButtonText => new(SystemColor("SystemColorButtonTextColor", UIElementType.ButtonText, Colors.White));
    public static SolidColorBrush Highlight => new(SystemColor("SystemColorHighlightColor", UIElementType.Highlight, Colors.Cyan));
    public static SolidColorBrush HighlightText => new(SystemColor("SystemColorHighlightTextColor", UIElementType.HighlightText, Colors.Black));
    public static SolidColorBrush GrayText => new(SystemColor("SystemColorGrayTextColor", UIElementType.GrayText, Colors.Gray));
}

/// <summary>
/// Spoken announcements for screen readers (Narrator, NVDA): a UIA notification raised from an element that is on
/// screen. Nothing is shown; nothing happens when no reader listens.
/// </summary>
public static class Announce
{
    public const string ActivityId = "CleanMyWindows.Announce";

    /// <param name="important">Interrupt what is being read (scan finished, errors); otherwise it queues politely.</param>
    public static void Say(UIElement? source, string? text, bool important = false)
    {
        if (source is null || string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var peer = FrameworkElementAutomationPeer.FromElement(source) ?? FrameworkElementAutomationPeer.CreatePeerForElement(source);
            peer?.RaiseNotificationEvent(
                AutomationNotificationKind.Other,
                important ? AutomationNotificationProcessing.ImportantMostRecent : AutomationNotificationProcessing.MostRecent,
                text,
                ActivityId);
        }
        catch (Exception)
        {
            // An element that left the tree has no peer: the announcement is dropped.
        }
    }
}
