using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Spruce.App;

public static partial class Program
{
    /// <summary>The single-instance key (per user session).</summary>
    private const string InstanceKey = "Spruce.Main";

    /// <summary>The UI thread's queue, captured on that thread in <see cref="Main"/>. Activation arrives on a pool thread,
    /// which must not touch the window (or ask it for its queue) directly.</summary>
    private static volatile DispatcherQueue? _uiQueue;

    /// <summary>
    /// Entry point (DISABLE_XAML_GENERATED_MAIN: there is no App.xaml). Installs the DispatcherQueue
    /// SynchronizationContext first, so view-model awaits and UiProgress callbacks come back on the UI thread.
    /// Arguments: <c>--demo</c> runs on example data even when the helper is installed; <c>--tour &lt;outDir&gt;</c>
    /// runs the screenshot tour and exits with its result (0 = every shot saved); <c>--holiday on|off</c> forces the
    /// theme (Spruce.Presentation LaunchOptions, docs/APP.md).
    ///
    /// Single instance: when Spruce is already running, this launch hands its activation to that process (which
    /// brings its window to the front, see <see cref="OnActivated"/>) and exits before any window or tray icon exists.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        // The tour is a separate, short-lived run: it never hands itself to (or registers as) the running Spruce.
        bool tour = Spruce.Presentation.Infrastructure.LaunchOptions.Parse(args).IsTour;
        // The app's AppUserModelID (also on the Start-menu shortcut): notifications, taskbar button and shortcut are one app.
        if (!tour) Tray.AppNotifier.SetProcessAumid();
        if (!tour && RedirectedToRunningInstance()) return 0;
        Application.Start(p =>
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            _uiQueue = queue;
            var context = new DispatcherQueueSynchronizationContext(queue);
            SynchronizationContext.SetSynchronizationContext(context);
            new App(args);
        });
        return App.ExitCode;
    }

    /// <summary>
    /// AppInstance.FindOrRegisterForKey: the first Spruce registers the key and listens for later launches; a later
    /// one redirects to it and returns true. If the instancing API fails, the app starts normally (logged).
    /// </summary>
    private static bool RedirectedToRunningInstance()
    {
        AppInstance key;
        try
        {
            key = AppInstance.FindOrRegisterForKey(InstanceKey);
        }
        catch (Exception e)
        {
            CrashLog.Write("single-instance", e);
            return false;
        }

        if (key.IsCurrent)
        {
            key.Activated += OnActivated;
            return false;
        }

        try
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // Let the running Spruce take the foreground (this process has it, as the one the user just launched).
            AllowSetForegroundWindow(key.ProcessId);
            // The redirect is async and this is the STA main thread before any message loop: run it on the pool
            // and wait with CoWaitForMultipleObjects so COM calls keep flowing (Windows App SDK's own pattern).
            // Not disposed: after a timeout the redirect task may still set it; the process exits right after.
            var done = new ManualResetEvent(false);
            _ = Task.Run(async () =>
            {
                try { await key.RedirectActivationToAsync(activation); }
                catch (Exception e) { CrashLog.Write("single-instance-redirect", e); }
                finally { done.Set(); }
            });
            nint[] handles = [done.SafeWaitHandle.DangerousGetHandle()];
            _ = CoWaitForMultipleObjects(0, 10_000, 1, handles, out _);
        }
        catch (Exception e)
        {
            CrashLog.Write("single-instance-redirect", e);
        }
        // Exit either way: a second copy must never add a second window or tray icon.
        return true;
    }

    /// <summary>Lets a new copy start as the main one (a restart): this process gives up the single-instance key.</summary>
    internal static void ReleaseInstanceKey()
    {
        try { AppInstance.GetCurrent().UnregisterKey(); }
        catch (Exception e) { CrashLog.Write("single-instance-release", e); }
    }

    /// <summary>The restart didn't happen (UAC declined): register the key again so later launches still come here.</summary>
    internal static void ReclaimInstanceKey()
    {
        try
        {
            var key = AppInstance.FindOrRegisterForKey(InstanceKey);
            if (!key.IsCurrent) return; // another copy took it meanwhile; this one keeps running without it
            key.Activated -= OnActivated;
            key.Activated += OnActivated;
        }
        catch (Exception e) { CrashLog.Write("single-instance-reclaim", e); }
    }

    /// <summary>Another launch was redirected here: a notification click, the Scheduled care task (--scheduled-care: remind
    /// only), the sign-in entry (--tray: nothing) or a normal launch (show the window and bring it to the front), see
    /// App.HandleActivation. Runs on a thread-pool thread: everything that touches the window is queued to the UI thread, and nothing here may
    /// throw (an exception on this thread would end the running Spruce).</summary>
    private static void OnActivated(object? sender, AppActivationArguments e)
    {
        try
        {
            _uiQueue?.TryEnqueue(() =>
            {
                try { App.HandleActivation(e); }
                catch (Exception ex) { CrashLog.Write("single-instance-activate", ex); }
            });
        }
        catch (Exception ex)
        {
            CrashLog.Write("single-instance-activate", ex);
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);

    [LibraryImport("ole32.dll")]
    private static partial int CoWaitForMultipleObjects(uint flags, uint timeoutMs, uint handleCount, nint[] handles, out uint index);
}
