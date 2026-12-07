namespace Spruce.Client.State;

/// <summary>
/// Id of a held cleanup, as the UI and the undo history carry it. A bare id is a hold in the user's own holding folder
/// (what every history entry written before the helper kept holds says); "h:&lt;run&gt;" is a hold the helper keeps;
/// "l:&lt;id&gt;|h:&lt;run&gt;" is one cleanup that held files in both. Local ids are timestamps, so they never start with
/// "l:" or "h:".
/// </summary>
public static class HeldRef
{
    public static string Make(string? localId, string? helperRunId) => (localId, helperRunId) switch
    {
        (null, null) => throw new ArgumentException("A held cleanup needs at least one side."),
        ({ } l, null) => l,
        (null, { } h) => "h:" + h,
        ({ } l, { } h) => "l:" + l + "|h:" + h,
    };

    public static bool TryParse(string id, out string? localId, out string? helperRunId)
    {
        localId = helperRunId = null;
        if (string.IsNullOrEmpty(id)) return false;
        if (!id.StartsWith("l:", StringComparison.Ordinal) && !id.StartsWith("h:", StringComparison.Ordinal))
        {
            localId = id;
            return true;
        }
        foreach (var part in id.Split('|'))
        {
            if (part.Length > 2 && part.StartsWith("l:", StringComparison.Ordinal) && localId is null) localId = part[2..];
            else if (part.Length > 2 && part.StartsWith("h:", StringComparison.Ordinal) && helperRunId is null) helperRunId = part[2..];
            else { localId = helperRunId = null; return false; }
        }
        return true;
    }
}
