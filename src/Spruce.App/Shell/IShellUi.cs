using Microsoft.UI.Xaml;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.App.Shell;

/// <summary>
/// What pages, controls and the tray ask of the shell: sheets, sounds, messages, Settings, confetti, diagnostics and
/// quitting. <see cref="MainWindow"/> implements it and hands itself down through constructors, so nothing below the
/// window reaches for a static locator. Only the process-level entry points (Program, the crash handler, the tour)
/// still use <c>App</c>'s statics.
/// </summary>
public interface IShellUi
{
    /// <summary>The window's sheet layer (confirmations, Settings, the welcome).</summary>
    SheetHost Sheets { get; }

    /// <summary>Plays a UI sound (nothing when sound is off or Windows is in a quiet time).</summary>
    void PlaySound(SoundEvent sound);

    /// <summary>A view-model message: failures go to the error bar, anything else to the toast.</summary>
    void ShowToast(string? text, string kind = "info");

    /// <summary>Shows a failure in the persistent error bar.</summary>
    void ShowError(string text);

    /// <summary>Opens Settings at a section ("general", "appearance", "schedule", "undo", "about").</summary>
    void OpenSettings(string section);

    /// <summary>Holiday confetti, from <paramref name="from"/>'s centre when given. Nothing when motion is reduced.</summary>
    void Celebrate(FrameworkElement? from = null);

    /// <summary>Settings › About › Export diagnostics: saves the zip and returns its path.</summary>
    Task<string> ExportDiagnosticsAsync(CancellationToken ct);

    /// <summary>Closes everything for real (the tray's Quit, "When I close the window: Quit").</summary>
    void Quit();
}

/// <summary>
/// The process-level services the window needs to implement <see cref="IShellUi"/>, supplied by the composition root
/// (App): the sound service, the diagnostics export, quitting, and a notification through the tray icon.
/// </summary>
public sealed record ShellServices(
    ISoundService? Sound,
    Func<CancellationToken, Task<string>> ExportDiagnostics,
    Action Quit,
    Action<string, string> Notify);
