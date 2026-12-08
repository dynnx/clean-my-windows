using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Journal;
using Spruce.Core.Tools;

namespace Spruce.Core.Engine;

internal enum StepClass { On, Off, Ignore, Unknown }

/// <summary>A step's program was cut off part-way (time limit): it may have changed some, all or nothing.</summary>
public sealed class CommandInterruptedException(string message) : Exception(message);

/// <summary>Turning a toggle off was refused because something other than Clean My Windows set it: a command it has no
/// record of running successfully, or a policy value (often the organisation's). Reported as ChangeStatus.SetOutside.</summary>
public sealed class SetOutsideException(string message) : InvalidOperationException(message);

/// <summary>Per-step-type capture, classification, apply and restore. All system access goes through SystemAccess.</summary>
internal static class StepOps
{
    public const string SetOutsideMessage = "Set outside Clean My Windows: it has no record of making this change, so it didn't run the script that reverses it. "
        + "Windows, you or another program set it; change it there, or use a restore point.";
    public const string UnfinishedCommandMessage = "Clean My Windows started this change but it didn't finish (it was stopped, or failed part-way), "
        + "so it can't tell what to reverse and didn't run the script that turns it off. Use the restore point made before that run.";

    // ── capture ──

    public static StepState Capture(TweakStep step, SystemAccess sys) => step switch
    {
        RegistryStep r => CaptureValue(sys.Registry, r.Hive, r.Path, r.Name),
        RegistryKeyStep k => CaptureKey(sys.Registry, k.Hive, k.Path),
        ServiceStep s => new ServiceState(s.Name, sys.Services.GetStartup(s.Name), SafeIsRunning(sys.Services, s.Name)),
        ScheduledTaskStep t => new TaskState(t.Path, sys.Tasks.IsEnabled(t.Path)),
        AppxStep a => CaptureAppx(sys.Appx, a.Package),
        CommandStep c => new CommandState(c.File, c.Args, c.UndoArgs, c.TimeoutSeconds),
        _ => throw new NotSupportedException($"Unknown step type {step.GetType().Name}"),
    };

    private static bool SafeIsRunning(IServiceControl svc, string name) =>
        svc.GetStartup(name) is not null && svc.IsRunning(name);

    public static RegistryValueState CaptureValue(IRegistry reg, RegHive hive, string path, string name)
    {
        var missing = TopMissingKey(reg, hive, path);
        var v = missing is null ? reg.GetValue(hive, path, name) : null;
        return new RegistryValueState(hive, path, name, v is null ? null : RegValueData.From(v), missing);
    }

    public static RegistryKeyState CaptureKey(IRegistry reg, RegHive hive, string path)
    {
        var missing = TopMissingKey(reg, hive, path);
        if (missing is not null) return new RegistryKeyState(hive, path, false, null, missing);
        var dv = reg.GetValue(hive, path, "");
        return new RegistryKeyState(hive, path, true, dv is null ? null : RegValueData.From(dv), null, CaptureTree(reg, hive, path));
    }

    /// <summary>Keys the catalogue adds or removes hold a handful of entries. A tree bigger than this is refused (the step
    /// then fails without changing anything) rather than journaled in part.</summary>
    public const int MaxTreeKeys = 2000;

    /// <summary>The key and everything below it, parents first.</summary>
    public static IReadOnlyList<RegKeySnapshot> CaptureTree(IRegistry reg, RegHive hive, string path)
    {
        var result = new List<RegKeySnapshot>();
        var queue = new Queue<string>();
        queue.Enqueue("");
        while (queue.Count > 0)
        {
            var rel = queue.Dequeue();
            if (result.Count >= MaxTreeKeys)
                throw new InvalidOperationException($@"{hive}\{path} holds more than {MaxTreeKeys} keys; Spruce won't change a key it can't fully record.");
            var full = rel.Length == 0 ? path : path.TrimEnd('\\') + "\\" + rel;
            var values = new List<RegNamedValue>();
            foreach (var name in reg.GetValueNames(hive, full).Order(StringComparer.OrdinalIgnoreCase))
                if (reg.GetValue(hive, full, name) is { } v)
                {
                    if (v.Kind == RegValueKind.Other)
                        throw new NotSupportedException($@"{hive}\{full} holds a registry value of a type Spruce can't record exactly ({(name.Length == 0 ? "(Default)" : name)}), so the key was left as it is.");
                    values.Add(new RegNamedValue(name, RegValueData.From(v)));
                }
            result.Add(new RegKeySnapshot(rel, values, reg.GetKeySecurity(hive, full)));
            foreach (var child in reg.GetSubKeyNames(hive, full).Order(StringComparer.OrdinalIgnoreCase))
                queue.Enqueue(rel.Length == 0 ? child : rel + "\\" + child);
        }
        return result;
    }

    private static void RestoreTree(IRegistry reg, RegHive hive, string path, IReadOnlyList<RegKeySnapshot> tree)
    {
        string Full(RegKeySnapshot node) => node.SubPath.Length == 0 ? path : path.TrimEnd('\\') + "\\" + node.SubPath;
        foreach (var node in tree)
        {
            var full = Full(node);
            if (!reg.KeyExists(hive, full)) reg.CreateKey(hive, full);
            foreach (var v in node.Values) reg.SetValue(hive, full, v.Name, v.Value.ToRegValue());
        }
    }

    /// <summary>Owner and permissions of a restored tree. Called last, after every key and value (the (Default) value
    /// included) is back, deepest key first: a key's own restored access list may no longer let Spruce create its
    /// children or write its values (polish plan 0.10).</summary>
    private static void RestoreTreeSecurity(IRegistry reg, RegHive hive, string path, IReadOnlyList<RegKeySnapshot> tree)
    {
        string Full(RegKeySnapshot node) => node.SubPath.Length == 0 ? path : path.TrimEnd('\\') + "\\" + node.SubPath;
        List<string>? failed = null;
        foreach (var node in tree.Reverse())
        {
            if (node.Security is not { } sddl) continue;
            // A re-created key that already has exactly the recorded descriptor (typically one whose entries are all
            // inherited) is left alone: writing it again would only add Windows' auto-inherit flag and needs privileges.
            if (string.Equals(reg.GetKeySecurity(hive, Full(node)), sddl, StringComparison.Ordinal)) continue;
            try { reg.SetKeySecurity(hive, Full(node), sddl); }
            catch (Exception e) when (e is UnauthorizedAccessException or InvalidOperationException or NotSupportedException
                                          or System.Security.SecurityException or IOException or ArgumentException)
            {
                (failed ??= []).Add($@"{hive}\{Full(node)}");
            }
        }
        if (failed is not null)
            throw new InvalidOperationException($"{string.Join(", ", failed.Take(3))}{(failed.Count > 3 ? $" and {failed.Count - 3} more" : "")}: "
                + "the key and its values are back, but Windows didn't let Clean My Windows put back its owner and permissions.");
    }

    private static AppxState CaptureAppx(IAppxPackages appx, string package)
    {
        var matches = appx.ListInstalled().Where(p => string.Equals(p.Name, package, StringComparison.OrdinalIgnoreCase)).ToList();
        return new AppxState(package, matches.Count > 0, matches.Count > 0 ? matches : null);
    }

    /// <summary>The top-most key on the path that doesn't exist yet, or null when the full path exists.</summary>
    public static string? TopMissingKey(IRegistry reg, RegHive hive, string path)
    {
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i <= parts.Length; i++)
        {
            var prefix = string.Join('\\', parts.Take(i));
            if (!reg.KeyExists(hive, prefix)) return prefix;
        }
        return null;
    }

    // ── classify ──

    public static StepClass Classify(TweakStep step, StepState state)
    {
        switch (step, state)
        {
            case (RegistryStep r, RegistryValueState v):
                var want = RegValueData.From(RegValues.FromJson(r.ValueKind, r.Value));
                return want.SameAs(v.Value) ? StepClass.On : StepClass.Off;
            case (RegistryKeyStep k, RegistryKeyState ks):
                return ks.Exists == k.Present ? StepClass.On : StepClass.Off;
            case (ServiceStep s, ServiceState ss):
                if (ss.Startup is null) return StepClass.Ignore;
                return ss.Startup == s.Startup ? StepClass.On : StepClass.Off;
            case (ScheduledTaskStep t, TaskState ts):
                if (ts.Enabled is null) return StepClass.Ignore;
                return ts.Enabled == t.Enabled ? StepClass.On : StepClass.Off;
            case (AppxStep, AppxState a):
                return a.Present ? StepClass.Off : StepClass.On;
            case (CommandStep, _):
                return StepClass.Unknown;
            default:
                return StepClass.Unknown;
        }
    }

    public static bool IsOnState(TweakStep step, StepState state) => Classify(step, state) == StepClass.On;

    // ── describe (journal + UI) ──

    public static string Describe(TweakStep step, bool turnOn) => step switch
    {
        RegistryStep r => turnOn
            ? $"Set {r.Hive}\\{r.Path}\\{r.Name} = {RegValues.Describe(RegValues.FromJson(r.ValueKind, r.Value))}"
            : $"Turn off {r.Hive}\\{r.Path}\\{r.Name}",
        RegistryKeyStep k => (k.Present == turnOn ? "Create key " : "Delete key ") + $"{k.Hive}\\{k.Path}",
        ServiceStep s => turnOn ? $"Service {s.Name} → {s.Startup}{(s.StopNow ? ", stop" : "")}" : $"Service {s.Name} → previous startup",
        ScheduledTaskStep t => $"Task {t.Path} → {((turnOn ? t.Enabled : !t.Enabled) ? "enabled" : "disabled")}",
        AppxStep a => turnOn ? $"Remove app {a.Package}" : $"Reinstall app {a.Package}",
        CommandStep c => turnOn ? $"Run {c.File} {string.Join(' ', c.Args)}" : $"Run {c.File} {string.Join(' ', c.UndoArgs ?? [])}",
        _ => step.GetType().Name,
    };

    // ── apply ──

    /// <summary>Puts the step into its ON state.</summary>
    public static async Task ApplyOnAsync(TweakStep step, SystemAccess sys, CancellationToken ct)
    {
        switch (step)
        {
            case RegistryStep r:
                sys.Registry.SetValue(r.Hive, r.Path, r.Name, RegValues.FromJson(r.ValueKind, r.Value));
                break;
            case RegistryKeyStep k:
                if (k.Present) CreateKeyWithDefault(sys.Registry, k);
                else sys.Registry.DeleteKey(k.Hive, k.Path);
                break;
            case ServiceStep s:
                if (sys.Services.GetStartup(s.Name) is null) break; // not installed on this PC: nothing to do
                sys.Services.SetStartup(s.Name, s.Startup);
                // A service others depend on keeps running until the restart (its new startup type applies then):
                // stopping it would stop those too, and nothing records them for undo.
                if (s.StopNow && sys.Services.IsRunning(s.Name) && !sys.Services.HasRunningDependents(s.Name)) sys.Services.Stop(s.Name);
                break;
            case ScheduledTaskStep t:
                if (sys.Tasks.IsEnabled(t.Path) is null) break;
                sys.Tasks.SetEnabled(t.Path, t.Enabled);
                break;
            case AppxStep a:
                if (sys.Appx.ListInstalled().Any(p => string.Equals(p.Name, a.Package, StringComparison.OrdinalIgnoreCase)))
                    sys.Appx.Remove(a.Package, alsoDeprovision: false); // stays re-installable for this user and new users
                break;
            case CommandStep c:
                await RunCommandAsync(sys, c.File, c.Args, c.TimeoutSeconds, ct).ConfigureAwait(false);
                break;
            default:
                throw new NotSupportedException(step.GetType().Name);
        }
    }

    /// <summary>
    /// Puts the step into its OFF state: the prior state Spruce recorded when it turned the step on, otherwise
    /// OffValue / OffDelete when the catalogue says so, otherwise a cautious inverse.
    /// </summary>
    /// <param name="spruceChangedIt">The journal shows Spruce (any tweak) once really changed this target. Without that,
    /// a policy value is taken for the organisation's own and left alone.</param>
    /// <param name="commandRanOk">For a command step: the journal shows Clean My Windows ran it successfully (and it wasn't
    /// undone or turned off since). Without that its undo script is never run (polish plan 0.9).</param>
    public static async Task ApplyOffAsync(TweakStep step, StepState? journalPrior, SystemAccess sys, CancellationToken ct, bool spruceChangedIt = false,
        bool commandRanOk = false)
    {
        if (step is CommandStep c)
        {
            if (!commandRanOk) throw new SetOutsideException(SetOutsideMessage);
            if (c.UndoArgs is null)
                throw new InvalidOperationException("This change can't be turned off on its own. Use the restore point made before it ran.");
            await RunCommandAsync(sys, c.File, c.UndoArgs, c.TimeoutSeconds, ct).ConfigureAwait(false);
            return;
        }

        // What was really there before Spruce changed it wins over the catalogue's generic OFF value: forcing an OFF
        // value can be worse than the user's own setting (HVCI=1 on a PC whose drivers can't take it, location Allow
        // over the user's Deny).
        if (journalPrior is not null)
        {
            await RestoreAsync(journalPrior, ok: true, sys, ct, gentle: true).ConfigureAwait(false);
            return;
        }

        // No record that Spruce set this. Under a policy path the value is most likely the organisation's own (Group
        // Policy, Intune, an MDM "education" profile): deleting it or writing an OFF value would undo their setting.
        if (!spruceChangedIt && step is RegistryStep or RegistryKeyStep && IsManagedPath(step is RegistryStep rp ? rp.Path : ((RegistryKeyStep)step).Path))
            throw new SetOutsideException("Clean My Windows didn't make this setting, and it is a policy (often set by your organisation through "
                + "Group Policy or device management), so it was left as it is.");

        switch (step)
        {
            case RegistryStep { OffValue: { } off } r:
                sys.Registry.SetValue(r.Hive, r.Path, r.Name, RegValues.FromJson(r.ValueKind, off));
                return;
            case RegistryStep r:
                // OffDelete, and Windows' default for almost every tweakable value (and every policy): "not set".
                sys.Registry.DeleteValue(r.Hive, r.Path, r.Name);
                return;
            case RegistryKeyStep k:
                if (k.Present) DeleteBareKey(sys.Registry, k.Hive, k.Path);
                else CreateKeyWithDefault(sys.Registry, k);
                return;
            case ServiceStep s:
                if (sys.Services.GetStartup(s.Name) is null) return;
                // Without a recorded prior Spruce never changed this service (or the ON state was already Windows' own).
                // Only a Disabled service is brought back, to Manual; nothing is ever promoted to Automatic by guesswork.
                if (s.Startup == ServiceStartup.Disabled && sys.Services.GetStartup(s.Name) == ServiceStartup.Disabled)
                    sys.Services.SetStartup(s.Name, ServiceStartup.Manual);
                return;
            case ScheduledTaskStep t:
                if (sys.Tasks.IsEnabled(t.Path) is null) return;
                sys.Tasks.SetEnabled(t.Path, !t.Enabled);
                return;
            case AppxStep a:
                if (!sys.Appx.ListInstalled().Any(p => string.Equals(p.Name, a.Package, StringComparison.OrdinalIgnoreCase))
                    && !await sys.Appx.ReinstallAsync(a.Package, ct).ConfigureAwait(false))
                    throw new InvalidOperationException($"Couldn't reinstall {a.Package} from the Store.");
                return;
            default:
                throw new NotSupportedException(step.GetType().Name);
        }
    }

    /// <summary>Registry paths that hold policy: what an organisation (or the user through gpedit) manages.</summary>
    public static bool IsManagedPath(string path)
    {
        var p = path.Replace('/', '\\').Trim('\\');
        return p.StartsWith(@"SOFTWARE\Policies\", StringComparison.OrdinalIgnoreCase)
               || p.Contains(@"\Policies\", StringComparison.OrdinalIgnoreCase)
               || p.Contains(@"\PolicyManager\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Deletes a key only while it holds nothing beyond a (Default) value; otherwise leaves it and says so.</summary>
    private static void DeleteBareKey(IRegistry reg, RegHive hive, string path)
    {
        if (!reg.KeyExists(hive, path)) return;
        if (reg.GetSubKeyNames(hive, path).Count > 0 || reg.GetValueNames(hive, path).Any(n => n.Length > 0))
            throw new InvalidOperationException($@"{hive}\{path} was left in place: other settings were added to it since.");
        reg.DeleteKey(hive, path);
    }

    private static void CreateKeyWithDefault(IRegistry reg, RegistryKeyStep k)
    {
        reg.CreateKey(k.Hive, k.Path);
        if (k.DefaultValue is not null) reg.SetValue(k.Hive, k.Path, "", new RegValue(RegValueKind.String, k.DefaultValue));
    }

    /// <summary>Runs a catalogue command to the end. Stop (<paramref name="ct"/>) is deliberately NOT passed to the program:
    /// killing DISM, Enable-WindowsOptionalFeature or a half-finished icacls/service script leaves servicing or a feature
    /// half-installed. The engine checks Stop before and after each step instead. Only the step's own time limit kills it,
    /// and that is reported as <see cref="CommandInterruptedException"/> (outcome unknown), never as a plain failure.</summary>
    /// <summary>A catalogue command that exits with this checked its preconditions and changed nothing.</summary>
    public const int RefusedExitCode = 3;

    private static async Task RunCommandAsync(SystemAccess sys, string file, IReadOnlyList<string> args, int timeoutSeconds, CancellationToken ct)
    {
        _ = ct;
        var exe = sys.Files.ExpandEnvironment(file);
        var res = await sys.Processes.RunAsync(exe, args, TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds)), CancellationToken.None).ConfigureAwait(false);
        if (res.TimedOut)
            throw new CommandInterruptedException($"{Path.GetFileName(exe.Replace('\\', '/'))} ran past its {Math.Max(1, timeoutSeconds)} s limit and was stopped part-way, "
                + "so Clean My Windows can't tell what it changed. Use the restore point made before the run if something looks wrong.");
        if (res.ExitCode != 0)
        {
            var msg = string.IsNullOrWhiteSpace(res.StdErr) ? res.StdOut : res.StdErr;
            var text = $"{Path.GetFileName(exe.Replace('\\', '/'))} exited with code {res.ExitCode}{(string.IsNullOrWhiteSpace(msg) ? "" : ": " + msg.Trim())}";
            // Exit code 3 is the catalogue's "checked first and changed nothing" (Repair Windows Update refusing while an
            // update installs): a plain failure. Any other failure may come part-way through a script that already did
            // some of its work (New-Item then icacls; Enable-WindowsOptionalFeature -All enabling parents, then failing),
            // so its outcome is unknown, like a timeout: undo and OFF never take it for "nothing to reverse".
            if (res.ExitCode == RefusedExitCode) throw new InvalidOperationException(text);
            throw new CommandInterruptedException(text + ". It may have done part of its work, so Clean My Windows can't tell what it changed.");
        }
    }

    /// <summary>Deletes keys from <paramref name="path"/> up to and including <paramref name="topCreated"/>, deepest first,
    /// stopping at the first key that holds any value or subkey.</summary>
    private static void PruneCreatedKeys(IRegistry reg, RegHive hive, string? path, string topCreated)
    {
        var top = topCreated.TrimEnd('\\');
        for (var cur = path?.TrimEnd('\\'); !string.IsNullOrEmpty(cur); cur = WinParent(cur))
        {
            if (!cur.Equals(top, StringComparison.OrdinalIgnoreCase) && !cur.StartsWith(top + "\\", StringComparison.OrdinalIgnoreCase)) break;
            if (reg.KeyExists(hive, cur))
            {
                if (reg.GetSubKeyNames(hive, cur).Count > 0 || reg.GetValueNames(hive, cur).Count > 0) break;
                try { reg.DeleteEmptyKey(hive, cur); }
                catch (ArgumentException) { break; } // the registry layer refuses broad keys: an empty one is left, harmlessly
            }
            if (cur.Equals(top, StringComparison.OrdinalIgnoreCase)) break;
        }
    }

    private static bool SameTree(IReadOnlyList<RegKeySnapshot> a, IReadOnlyList<RegKeySnapshot> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i].SubPath, b[i].SubPath, StringComparison.OrdinalIgnoreCase) || a[i].Values.Count != b[i].Values.Count) return false;
            for (var j = 0; j < a[i].Values.Count; j++)
                if (!string.Equals(a[i].Values[j].Name, b[i].Values[j].Name, StringComparison.OrdinalIgnoreCase) || !a[i].Values[j].Value.SameAs(b[i].Values[j].Value))
                    return false;
        }
        return true;
    }

    private static string? WinParent(string path)
    {
        var i = path.TrimEnd('\\').LastIndexOf('\\');
        return i <= 0 ? null : path[..i];
    }

    /// <summary>Whether the thing a step changed still looks the way the step left it (its recorded after-state).
    /// False = someone changed it since (the user, Group Policy, another program or a later run). Null = can't tell.</summary>
    public static bool? StillAsLeft(StepState after, SystemAccess sys)
    {
        switch (after)
        {
            case RegistryValueState a:
                var now = CaptureValue(sys.Registry, a.Hive, a.Path, a.Name).Value;
                return a.Value is null ? now is null : a.Value.SameAs(now);
            case RegistryKeyState k:
                return sys.Registry.KeyExists(k.Hive, k.Path) == k.Exists;
            case ServiceState svc:
                return sys.Services.GetStartup(svc.Name) == svc.Startup;
            case TaskState t:
                return sys.Tasks.IsEnabled(t.Path) == t.Enabled;
            case DnsState or PowerSettingState or FileState:
                return ToolStates.Holds(after, sys);
            default:
                return null;
        }
    }

    /// <summary>The state turning <paramref name="step"/> ON is about to write, said in advance for the journal
    /// (<see cref="StepRecord.OnState"/>). Null when it can't be (commands, a service or task that isn't there).</summary>
    public static StepState? OnStateOf(TweakStep step, StepState prior)
    {
        try
        {
            return (step, prior) switch
            {
                (RegistryStep r, _) => new RegistryValueState(r.Hive, r.Path, r.Name, RegValueData.From(RegValues.FromJson(r.ValueKind, r.Value)), null),
                (RegistryKeyStep k, _) => new RegistryKeyState(k.Hive, k.Path, k.Present, null, null),
                (ServiceStep sv, ServiceState { Startup: not null }) => new ServiceState(sv.Name, sv.Startup, false),
                (ScheduledTaskStep t, TaskState { Enabled: not null }) => new TaskState(t.Path, t.Enabled),
                (AppxStep a, _) => new AppxState(a.Package, false, null),
                _ => null,
            };
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or FormatException or ArgumentException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether the target <paramref name="state"/> describes holds exactly that state now, in what undo could
    /// restore: a registry value's data, a key's existence (and its whole tree when one was captured), a service's
    /// startup type, a task's enabled flag, a Store app's presence. Null = can't tell (commands, odd value types).</summary>
    public static bool? Holds(StepState state, SystemAccess sys)
    {
        try
        {
            switch (state)
            {
                case RegistryValueState v:
                    var now = CaptureValue(sys.Registry, v.Hive, v.Path, v.Name).Value;
                    return v.Value is null ? now is null : v.Value.SameAs(now);
                case RegistryKeyState k:
                    var exists = sys.Registry.KeyExists(k.Hive, k.Path);
                    if (exists != k.Exists) return false;
                    return !k.Exists || k.Tree is not { } tree || SameTree(tree, CaptureTree(sys.Registry, k.Hive, k.Path));
                case ServiceState svc:
                    return sys.Services.GetStartup(svc.Name) == svc.Startup;
                case TaskState t:
                    return sys.Tasks.IsEnabled(t.Path) == t.Enabled;
                case AppxState a:
                    return sys.Appx.ListInstalled().Any(p => string.Equals(p.Name, a.Package, StringComparison.OrdinalIgnoreCase)) == a.Present;
                case DnsState or PowerSettingState or FileState:
                    return ToolStates.Holds(state, sys);
                default:
                    return null;
            }
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    // ── restore (undo) ──

    /// <summary>Puts the system back to a recorded prior state. ok = the step's recorded outcome (null = unknown).
    /// gentle = used when turning a toggle off long after it was applied: a key Spruce once created is left in place
    /// (other values may live there by now) and only the value is removed. Undo uses the exact form.</summary>
    public static async Task RestoreAsync(StepState prior, bool? ok, SystemAccess sys, CancellationToken ct, bool gentle = false, StepState? after = null)
    {
        switch (prior)
        {
            case RegistryValueState v:
                if (v.MissingKeyFrom is not null && gentle)
                {
                    sys.Registry.DeleteValue(v.Hive, v.Path, v.Name);
                }
                else if (v.MissingKeyFrom is not null)
                {
                    // The key didn't exist: the change created it. Remove the value, then each key Spruce created, deepest
                    // first, but only while it is empty: Group Policy, Intune or a later run may keep settings there now.
                    sys.Registry.DeleteValue(v.Hive, v.Path, v.Name);
                    PruneCreatedKeys(sys.Registry, v.Hive, v.Path, v.MissingKeyFrom);
                }
                else if (v.Value is null) sys.Registry.DeleteValue(v.Hive, v.Path, v.Name);
                else sys.Registry.SetValue(v.Hive, v.Path, v.Name, v.Value.ToRegValue());
                break;

            case RegistryKeyState k:
                if (k.Exists)
                {
                    if (!sys.Registry.KeyExists(k.Hive, k.Path)) sys.Registry.CreateKey(k.Hive, k.Path);
                    if (k.Tree is not null) RestoreTree(sys.Registry, k.Hive, k.Path, k.Tree);
                    if (k.DefaultValue is not null) sys.Registry.SetValue(k.Hive, k.Path, "", k.DefaultValue.ToRegValue());
                    else sys.Registry.DeleteValue(k.Hive, k.Path, "");
                    if (k.Tree is not null) RestoreTreeSecurity(sys.Registry, k.Hive, k.Path, k.Tree);
                }
                else if (gentle)
                {
                    // Turning off long after: the key goes only while it still holds nothing but what the step makes
                    // (no subkeys, no values beyond (Default)); something else may keep its settings there by now.
                    DeleteBareKey(sys.Registry, k.Hive, k.Path);
                }
                else
                {
                    // Undo of a key the step created: only if it still holds exactly what the step left there (its recorded
                    // after-state), or, with no after-state, nothing beyond a (Default) value.
                    if (sys.Registry.KeyExists(k.Hive, k.Path))
                    {
                        var unchanged = after is RegistryKeyState { Exists: true, Tree: { } leftTree }
                            ? SameTree(leftTree, CaptureTree(sys.Registry, k.Hive, k.Path))
                            : sys.Registry.GetSubKeyNames(k.Hive, k.Path).Count == 0 && sys.Registry.GetValueNames(k.Hive, k.Path).All(n => n.Length == 0);
                        if (!unchanged)
                            throw new InvalidOperationException($@"{k.Hive}\{k.Path} was left in place: other settings were added to it since.");
                        sys.Registry.DeleteKey(k.Hive, k.Path);
                    }
                    if (k.MissingKeyFrom is not null) PruneCreatedKeys(sys.Registry, k.Hive, WinParent(k.Path), k.MissingKeyFrom);
                }
                break;

            case ServiceState s:
                if (s.Startup is null) break; // wasn't installed; nothing was changed
                if (sys.Services.GetStartup(s.Name) is null) throw new InvalidOperationException($"Service {s.Name} is no longer installed.");
                if (sys.Services.GetStartup(s.Name) != s.Startup) sys.Services.SetStartup(s.Name, s.Startup.Value);
                if (s.Running && !sys.Services.IsRunning(s.Name)) sys.Services.Start(s.Name);
                // Undo is exact: a service the change started (turning a toggle off restarts it) is stopped again.
                else if (!s.Running && !gentle && sys.Services.IsRunning(s.Name) && !sys.Services.HasRunningDependents(s.Name)) sys.Services.Stop(s.Name);
                break;

            case TaskState t:
                if (t.Enabled is null) break;
                if (sys.Tasks.IsEnabled(t.Path) is null) throw new InvalidOperationException($"Task {t.Path} no longer exists.");
                if (sys.Tasks.IsEnabled(t.Path) != t.Enabled) sys.Tasks.SetEnabled(t.Path, t.Enabled.Value);
                break;

            case AppxState a:
                if (!a.Present)
                {
                    // Only turning a removal off reinstalls an app; undoing that removes it again (still re-installable).
                    if (!gentle && sys.Appx.ListInstalled().Any(p => string.Equals(p.Name, a.Package, StringComparison.OrdinalIgnoreCase)))
                        sys.Appx.Remove(a.Package, alsoDeprovision: false);
                    break;
                }
                if (sys.Appx.ListInstalled().Any(p => string.Equals(p.Name, a.Package, StringComparison.OrdinalIgnoreCase))) break;
                if (!await sys.Appx.ReinstallAsync(a.Package, ct).ConfigureAwait(false))
                    throw new InvalidOperationException($"Couldn't reinstall {a.Package} from the Store.");
                break;

            case CommandState c:
                if (c.AlreadyDone) break; // nothing was run: the target state was already there
                if (ok == false) break; // the command failed, so there is nothing to reverse
                if (ok is null)
                    throw new InvalidOperationException($"{Path.GetFileName(c.File.Replace('\\', '/'))} didn't finish cleanly (it was stopped, or failed part-way), "
                        + "so Clean My Windows can't tell whether it changed anything. It was not reversed blindly; use the restore point made before the run.");
                if (c.ReverseArgs is null)
                    throw new InvalidOperationException($"{c.File} {string.Join(' ', c.RanArgs)} can't be reversed. Use the restore point made before it ran.");
                await RunCommandAsync(sys, c.File, c.ReverseArgs, c.TimeoutSeconds, ct).ConfigureAwait(false);
                break;

            case DnsState or PowerSettingState or FileState:
                await ToolStates.RestoreAsync(prior, sys, ct).ConfigureAwait(false);
                break;

            default:
                throw new NotSupportedException(prior.GetType().Name);
        }
    }
}
