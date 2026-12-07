using Microsoft.Win32;
using Spruce.Core.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// WinRegistry against the real registry, under HKCU\Software\SpruceTest\&lt;guid&gt; only (removed afterwards).
/// Proves: every value kind round-trips exactly (including DWORD/QWORD high bits and unexpanded REG_EXPAND_SZ), values
/// land with the right native type, key create/delete and the broad-key guard work, and the helper's SID mapping
/// (HKCU → HKEY_USERS\&lt;sid&gt;) reaches the same hive as the process's own HKCU.
/// Can't prove: HKLM writes or the helper running as LocalSystem against another user's loaded hive (the runner has
/// one signed-in account; HKLM is left untouched on purpose).
/// </summary>
public sealed class RegistryTests : IDisposable
{
    private readonly string _path = @"Software\SpruceTest\" + Guid.NewGuid().ToString("N");
    private readonly WinRegistry _reg = new();

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows()) return;
        Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\SpruceTest", writable: false);
        if (parent is not null && parent.SubKeyCount == 0 && parent.ValueCount == 0)
            Registry.CurrentUser.DeleteSubKey(@"Software\SpruceTest", throwOnMissingSubKey: false);
    }

    public static TheoryData<string, RegValueKind, object, RegistryValueKind> Values() => new()
    {
        { "dword", RegValueKind.DWord, 0x12345678u, RegistryValueKind.DWord },
        { "dwordHigh", RegValueKind.DWord, 0xFFFFFFFEu, RegistryValueKind.DWord },
        { "qword", RegValueKind.QWord, 0x0123456789ABCDEFul, RegistryValueKind.QWord },
        { "qwordHigh", RegValueKind.QWord, ulong.MaxValue, RegistryValueKind.QWord },
        { "string", RegValueKind.String, "Clean My Windows ✓ ünïcode", RegistryValueKind.String },
        { "empty", RegValueKind.String, "", RegistryValueKind.String },
        { "expand", RegValueKind.ExpandString, @"%SystemRoot%\System32", RegistryValueKind.ExpandString },
        { "multi", RegValueKind.MultiString, new[] { "one", "two", "", "four" }, RegistryValueKind.MultiString },
        { "binary", RegValueKind.Binary, new byte[] { 0, 1, 2, 0xFE, 0xFF }, RegistryValueKind.Binary },
        { "binaryEmpty", RegValueKind.Binary, Array.Empty<byte>(), RegistryValueKind.Binary },
    };

    [WindowsTheory]
    [MemberData(nameof(Values))]
    public void Value_round_trips_exactly(string name, RegValueKind kind, object data, RegistryValueKind native)
    {
        _reg.SetValue(RegHive.HKCU, _path, name, new RegValue(kind, data));

        var back = _reg.GetValue(RegHive.HKCU, _path, name);
        Assert.NotNull(back);
        Assert.Equal(kind, back.Kind);
        Assert.Equal(data, back.Data);

        // The native type is right too (read with the plain .NET API, not through WinRegistry).
        using var key = Registry.CurrentUser.OpenSubKey(_path, writable: false)!;
        Assert.Equal(native, key.GetValueKind(name));
        if (kind == RegValueKind.ExpandString)
            Assert.Equal(data, key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));

        Assert.Contains(name, _reg.GetValueNames(RegHive.HKCU, _path));
        _reg.DeleteValue(RegHive.HKCU, _path, name);
        Assert.Null(_reg.GetValue(RegHive.HKCU, _path, name));
        _reg.DeleteValue(RegHive.HKCU, _path, name); // missing: no-op
    }

    [WindowsFact]
    public void Keys_are_created_listed_and_deleted()
    {
        var child = _path + @"\Child\Grandchild";
        Assert.False(_reg.KeyExists(RegHive.HKCU, _path));
        _reg.CreateKey(RegHive.HKCU, child);
        Assert.True(_reg.KeyExists(RegHive.HKCU, child));
        Assert.Equal(new[] { "Child" }, _reg.GetSubKeyNames(RegHive.HKCU, _path));
        _reg.SetValue(RegHive.HKCU, child, "", new RegValue(RegValueKind.String, "default value"));
        Assert.Equal("default value", _reg.GetValue(RegHive.HKCU, child, "")?.Data);

        _reg.DeleteKey(RegHive.HKCU, _path + @"\Child"); // recursive
        Assert.False(_reg.KeyExists(RegHive.HKCU, child));
        Assert.True(_reg.KeyExists(RegHive.HKCU, _path));
        _reg.DeleteKey(RegHive.HKCU, _path + @"\Child"); // missing: no-op

        Assert.Empty(_reg.GetValueNames(RegHive.HKCU, _path + @"\Missing"));
        Assert.Null(_reg.GetValue(RegHive.HKCU, _path + @"\Missing", "x"));
    }

    [WindowsFact]
    public void Refuses_to_delete_a_broad_key()
    {
        _reg.CreateKey(RegHive.HKCU, _path);
        Assert.Throws<ArgumentException>(() => _reg.DeleteKey(RegHive.HKCU, @"Software\SpruceTest"));
        Assert.Throws<ArgumentException>(() => _reg.DeleteKey(RegHive.HKCU, @"Software\Policies\Microsoft"));
        Assert.True(_reg.KeyExists(RegHive.HKCU, _path));
    }

    [WindowsFact]
    public void Sid_mapped_HKCU_is_the_same_hive_as_the_process_HKCU()
    {
        var mapped = new WinRegistry(TestEnv.CurrentUserSid);
        mapped.SetValue(RegHive.HKCU, _path, "viaSid", new RegValue(RegValueKind.DWord, 7u));
        Assert.Equal(7u, _reg.GetValue(RegHive.HKCU, _path, "viaSid")?.Data);

        _reg.SetValue(RegHive.HKCU, _path, "viaHkcu", new RegValue(RegValueKind.String, "x"));
        Assert.Equal("x", mapped.GetValue(RegHive.HKCU, _path, "viaHkcu")?.Data);

        // The broad-key guard counts from below the SID.
        Assert.Throws<ArgumentException>(() => mapped.DeleteKey(RegHive.HKCU, @"Software\SpruceTest"));
        Assert.Throws<ArgumentException>(() => new WinRegistry(@"S-1-5-21\..\x"));
    }

    [WindowsFact]
    public void Reads_HKLM_through_the_64_bit_view()
    {
        // Read-only. ProgramFilesDir in the 64-bit view is "C:\Program Files"; WOW6432Node would say "(x86)".
        var v = _reg.GetValue(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion", "ProgramFilesDir");
        Assert.NotNull(v);
        Assert.DoesNotContain("(x86)", (string)v.Data, StringComparison.OrdinalIgnoreCase);
    }
}
