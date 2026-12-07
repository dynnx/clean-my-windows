namespace Spruce.Core.Abstractions;

/// <summary>
/// Store package name → Microsoft Store product id, the way back for a removed built-in app ("winget install --id
/// &lt;id&gt; -s msstore"). Every Store-app step in the catalog needs an id here, or a description that says plainly it
/// can't be reinstalled (<see cref="NoWayBack"/>); Spruce.Catalog.Tests checks it. Ids were checked with
/// "winget show --id &lt;id&gt; -s msstore" on 2026-12-07.
/// </summary>
public static class StoreAppIds
{
    /// <summary>Words a description must contain when the package has no Store id.</summary>
    public const string NoWayBack = "can't be reinstalled";

    public static IReadOnlyDictionary<string, string> Known { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.BingNews"] = "9WZDNCRFHVFW",
        ["Microsoft.BingWeather"] = "9WZDNCRFJ3Q2",
        ["Microsoft.WindowsCalculator"] = "9WZDNCRFHVN5",
        ["Microsoft.MicrosoftSolitaireCollection"] = "9WZDNCRFHWD2",
        ["Microsoft.ZuneMusic"] = "9WZDNCRFJ3PT",
        ["Microsoft.ZuneVideo"] = "9WZDNCRFJ3P2",
        ["Microsoft.WindowsAlarms"] = "9WZDNCRFJ3PR",
        ["Microsoft.WindowsCamera"] = "9WZDNCRFJBBG",
        ["microsoft.windowscommunicationsapps"] = "9WZDNCRFHVQM",
        ["Microsoft.GetHelp"] = "9PKDZBMV1H3T",
        ["Microsoft.Paint"] = "9PCFS5B6T72H",
        ["Microsoft.ScreenSketch"] = "9MZ95KL8MR0L",
        ["Microsoft.WindowsNotepad"] = "9MSMLRH6LZF3",
        ["Microsoft.WindowsSoundRecorder"] = "9WZDNCRFHWKN",
        ["Microsoft.Windows.Photos"] = "9WZDNCRFJBH4",
        ["Microsoft.Todos"] = "9NBLGGH5R558",
        ["Microsoft.PowerAutomateDesktop"] = "9NFTCH6J7FHV",
        ["Microsoft.MicrosoftStickyNotes"] = "9NBLGGH4QGHW",
        ["Microsoft.GamingApp"] = "9MV0B5HZVK9Z",
        ["Microsoft.YourPhone"] = "9NMPJ99VJBWV",
        ["Clipchamp.Clipchamp"] = "9P1J8S7CCWWT",
        ["Microsoft.MicrosoftOfficeHub"] = "9WZDNCRD29V9",
        ["Microsoft.WindowsFeedbackHub"] = "9NBLGGH4R32N",
        ["Microsoft.WindowsMaps"] = "9WZDNCRDTBVB",
        ["MicrosoftCorporationII.QuickAssist"] = "9P7BP5VNWKX5",
        ["Microsoft.Copilot"] = "9NHT9RB2F4HD",
        ["Microsoft.OutlookForWindows"] = "9NRX63209R7B",
        ["Microsoft.WindowsTerminal"] = "9N0DX20HK701",
        ["Microsoft.XboxGamingOverlay"] = "9NZKPSTSNW4P",
        ["Microsoft.XboxIdentityProvider"] = "9WZDNCRD1HKW",
        ["Microsoft.Xbox.TCUI"] = "9NKNC0LD5NN6",
        ["Microsoft.XboxSpeechToTextOverlay"] = "9P086NHDNB9W",
        ["MicrosoftWindows.Client.WebExperience"] = "9MSSGKG348SP",
        ["MicrosoftWindows.CrossDevice"] = "9NTXGKQ8P7N0",
    };
}
