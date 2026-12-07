using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Spruce.App;

public static class Program
{
    /// <summary>
    /// Entry point (DISABLE_XAML_GENERATED_MAIN: there is no App.xaml). Installs the DispatcherQueue
    /// SynchronizationContext first, so view-model awaits and UiProgress callbacks come back on the UI thread.
    /// Arguments: <c>--demo</c> runs on example data even when the helper is installed.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App(args);
        });
        return 0;
    }
}
