using System.Text.RegularExpressions;

namespace Spruce.Ipc;

/// <summary>Shape checks the helper runs on every request before it reaches a handler.
/// Ids are short plain tokens; nothing that could be a path, a command or a wildcard gets through.</summary>
public static partial class RequestValidator
{
    public const int MaxListCount = 2000;
    public const int MaxIdLength = 128;

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[A-Za-z0-9_-]{16,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();

    // Appx package Name: letters, digits, dots and hyphens (e.g. Microsoft.BingNews, Clipchamp.Clipchamp).
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9.-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex PackageNamePattern();

    public static bool IsValidId(string? s) => s is not null && IdPattern().IsMatch(s) && !s.Contains("..", StringComparison.Ordinal);
    public static bool IsValidToken(string? s) => s is not null && TokenPattern().IsMatch(s);
    public static bool IsValidPackageName(string? s) => s is not null && PackageNamePattern().IsMatch(s) && !s.Contains("..", StringComparison.Ordinal);

    /// <summary>Null when the request is acceptable, otherwise a short reason for a BadRequest reply.</summary>
    public static string? Validate(HelperRequest request)
    {
        if (request.Id <= 0) return "Request id must be a positive number.";
        if (request.TraceId is not null && !IpcTrace.IsValid(request.TraceId)) return "Invalid traceId.";
        return request switch
        {
            HelloRequest r => r.ClientVersion is not { Length: > 0 and <= 64 } ? "Client version must be 1-64 characters."
                : r.CatalogHash is not null && !IsHex(r.CatalogHash) ? "Invalid catalogHash."
                : null,
            DetectTweaksRequest r => Ids(r.TweakIds, "tweakIds", allowEmpty: true),
            ApplyTweaksRequest r => r.Changes.Count == 0 ? "changes is empty."
                : r.Changes.Count > MaxListCount ? "Too many changes."
                : r.Changes.Any(c => c is null || !IsValidId(c.Id)) ? "A change has an invalid id."
                : r.Changes.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != r.Changes.Count ? "A tweak id appears twice."
                : null,
            UndoRunRequest r => IsValidId(r.RunId) ? null : "Invalid runId.",
            UndoTweakRequest r => !IsValidId(r.RunId) ? "Invalid runId." : !IsValidId(r.TweakId) ? "Invalid tweakId." : null,
            ListRunsRequest => null,
            ScanJunkRequest r => Ids(r.RuleIds, "ruleIds", allowEmpty: false),
            CleanJunkRequest r => !IsValidToken(r.ScanToken) ? "Invalid scanToken." : Ids(r.ItemIds, "itemIds", allowEmpty: false),
            RunMaintenanceRequest r => IsValidId(r.ActionId) ? null : "Invalid actionId.",
            CreateRestorePointRequest or DefenderStatusRequest or RemoveThreatsRequest or TrimStandbyMemoryRequest => null,
            DefenderScanRequest r => Enum.IsDefined(r.Kind) ? null : "Invalid scan kind.",
            RemoveAppxRequest r => Packages(r.Names),
            ReinstallAppxRequest r => Packages(r.Names),
            ListHoldingsRequest or ExportDiagnosticsRequest => null,
            LensVolumeRequest r => r.Drive is { Length: 1 } d && char.IsAsciiLetter(d[0]) ? null : "Invalid drive.",
            RestoreHoldingRequest r => !IsValidId(r.RunId) ? "Invalid runId."
                : r.ItemIds is null ? null
                : Ids(r.ItemIds, "itemIds", allowEmpty: true),
            CancelRequest r => r.TargetId > 0 ? null : "Invalid targetId.",
            _ => "Unsupported request type.",
        };
    }

    private static bool IsHex(string s) => s.Length is > 0 and <= 128 && s.All(char.IsAsciiHexDigit);

    private static string? Ids(IReadOnlyList<string> ids, string field, bool allowEmpty)
    {
        if (ids.Count == 0) return allowEmpty ? null : $"{field} is empty.";
        if (ids.Count > MaxListCount) return $"Too many entries in {field}.";
        foreach (var id in ids)
            if (!IsValidId(id)) return $"Invalid entry in {field}.";
        return null;
    }

    private static string? Packages(IReadOnlyList<string> names)
    {
        if (names.Count == 0) return "names is empty.";
        if (names.Count > 200) return "Too many package names.";
        foreach (var n in names)
            if (!IsValidPackageName(n)) return "Invalid package name.";
        return null;
    }
}
