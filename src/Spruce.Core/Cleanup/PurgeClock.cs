using System.Text.Json;

namespace Spruce.Core.Cleanup;

/// <summary>
/// Whether held files that look expired may really be deleted now. Holds expire by the wall clock (7 days), and the
/// wall clock can jump: a bad time sync or a wrong manual change moves it forward by weeks, and every hold would be
/// purged at once although the user's real week hasn't passed. This keeps the last time a purge pass ran in a small
/// file; when the clock is suddenly more than <see cref="JumpLimit"/> past it, nothing is purged for another
/// <see cref="Grace"/>, counted from that moment. A PC that simply wasn't used for a month keeps its expired holds a week
/// longer (only disk space); a clock that jumped can't take the user's files with it.
/// A state file that exists but can't be read (antivirus holding it, a half-written copy) means "don't purge this time".
/// </summary>
public sealed class PurgeClock(string stateFile)
{
    public static readonly TimeSpan JumpLimit = TimeSpan.FromDays(30);
    public static readonly TimeSpan Grace = TimeSpan.FromDays(7);

    private sealed record State(DateTimeOffset LastSeenUtc, DateTimeOffset? HoldUntilUtc);

    public readonly record struct Verdict(bool MayPurge, DateTimeOffset? HoldUntil);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>One purge pass at <paramref name="now"/>. Records it, and says whether expired holds may be deleted;
    /// when not, <see cref="Verdict.HoldUntil"/> is when they may.</summary>
    public Verdict Check(DateTimeOffset now)
    {
        State? state;
        try
        {
            state = File.Exists(stateFile) ? JsonSerializer.Deserialize<State>(File.ReadAllText(stateFile), Json) : null;
            if (File.Exists(stateFile) && state is null) return new Verdict(false, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new Verdict(false, null);
        }

        var holdUntil = state?.HoldUntilUtc;
        if (state is not null && now - state.LastSeenUtc > JumpLimit) holdUntil = now + Grace;
        var may = holdUntil is not { } h || now >= h;
        if (may) holdUntil = null;
        Save(new State(now, holdUntil));
        return new Verdict(may, holdUntil);
    }

    /// <summary>Read-only: whether expiry is being held back at <paramref name="now"/> (a jump is pending, or the grace
    /// week after one is running, or the state can't be read). Lists and restores use it so a hold that is kept is
    /// also shown and restorable.</summary>
    public bool HoldsBack(DateTimeOffset now)
    {
        try
        {
            if (!File.Exists(stateFile)) return false;
            if (JsonSerializer.Deserialize<State>(File.ReadAllText(stateFile), Json) is not { } state) return true;
            return now - state.LastSeenUtc > JumpLimit || state.HoldUntilUtc is { } h && now < h;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return true;
        }
    }

    private void Save(State state)
    {
        try
        {
            var dir = Path.GetDirectoryName(stateFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = stateFile + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, Json));
            Spruce.Core.IO.DurableFile.Replace(tmp, stateFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
