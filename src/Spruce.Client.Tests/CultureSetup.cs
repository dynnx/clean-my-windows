using System.Globalization;
using System.Runtime.CompilerServices;

namespace Spruce.Client.Tests;

/// <summary>The services and view-models format numbers, sizes and dates in the user's culture: the tests pin it to en-US so their
/// expectations ("1,204", "Dec 14", "7:00 PM") hold on any machine.</summary>
internal static class CultureSetup
{
    [ModuleInitializer]
    internal static void PinEnUs()
    {
        // ICU (macOS, Linux, recent Windows) puts a narrow no-break space before AM/PM; the expectations use the classic
        // Windows en-US patterns with a plain space.
        var en = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        var dt = en.DateTimeFormat;
        dt.ShortTimePattern = dt.ShortTimePattern.Replace('\u202F', ' ');
        dt.LongTimePattern = dt.LongTimePattern.Replace('\u202F', ' ');
        CultureInfo.DefaultThreadCurrentCulture = en;
        CultureInfo.DefaultThreadCurrentUICulture = en;
        CultureInfo.CurrentCulture = en;
        CultureInfo.CurrentUICulture = en;
    }
}
