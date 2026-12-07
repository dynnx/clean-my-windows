namespace Spruce.Presentation.Infrastructure;

/// <summary>
/// "Should Spruce keep quiet right now?" from Windows' notification state (SHQueryUserNotificationState), asked at
/// most once per <c>cacheMillis</c> because sounds can play many times a second. The app supplies the query
/// (a P/Invoke); a failed query (null) counts as not quiet.
///
/// Not covered: Focus / Do not disturb. SHQueryUserNotificationState has no documented value for it (QUNS_QUIET_TIME
/// is Windows' first-run quiet time, the hour after a user's first sign-in following a clean install or upgrade), so
/// with Focus on and no full-screen app sounds still play. Muting for Focus needs another source, checked on Windows.
/// </summary>
public sealed class QuietCheck(Func<int?> queryState, Func<long> millis, long cacheMillis = 5000)
{
    // QUERY_USER_NOTIFICATION_STATE (shellapi.h).
    public const int NotPresent = 1;
    public const int Busy = 2;
    public const int RunningD3DFullScreen = 3;
    public const int PresentationMode = 4;
    public const int AcceptsNotifications = 5;
    public const int QuietTime = 6;
    public const int App = 7;

    private readonly Lock _gate = new();
    private long _checkedAt;
    private bool _hasValue;
    private bool _quiet;

    /// <summary>Busy (a full-screen app), a full-screen Direct3D game, presentation mode and first-run quiet time
    /// (QUNS_QUIET_TIME: the first hour after a user's first sign-in following a clean install or upgrade; not Focus).</summary>
    public static bool IsQuietState(int state) => state is Busy or RunningD3DFullScreen or PresentationMode or QuietTime;

    public bool IsQuiet
    {
        get
        {
            var now = millis();
            lock (_gate)
            {
                if (_hasValue && now - _checkedAt < cacheMillis && now >= _checkedAt) return _quiet;
                int? state;
                try { state = queryState(); }
                catch (Exception) { state = null; }
                _quiet = state is { } s && IsQuietState(s);
                _checkedAt = now;
                _hasValue = true;
                return _quiet;
            }
        }
    }
}
