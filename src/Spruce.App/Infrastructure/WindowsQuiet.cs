using System.Runtime.InteropServices;
using Spruce.Presentation.Infrastructure;

namespace Spruce.App.Infrastructure;

/// <summary>
/// Windows' "don't disturb" state for the sounds (MediaSoundService.IsQuiet): first-run quiet time, presentation
/// mode, a full-screen app or Direct3D game. Focus / Do not disturb is not reported by this API (see QuietCheck). Read with SHQueryUserNotificationState and cached for 5 seconds
/// (QuietCheck, tested in Spruce.Presentation.Tests).
/// </summary>
internal static partial class WindowsQuiet
{
    public static QuietCheck Create() => new(Query, () => Environment.TickCount64);

    private static int? Query()
    {
        try { return SHQueryUserNotificationState(out var state) == 0 ? state : null; }
        catch (Exception) { return null; }
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);
}
