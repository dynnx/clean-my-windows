using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Spruce.Windows;

/// <summary>Turns one privilege of this process's token on for a short block and back to how it was when disposed.
/// Used to put back a registry key's owner (SeRestorePrivilege lets SYSTEM set any owner, such as TrustedInstaller).
/// A privilege the token doesn't hold can't be turned on: <see cref="Enabled"/> is false then, and nothing changes.</summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed class TokenPrivilege : IDisposable
{
    private readonly Native.LUID _luid;
    private readonly bool _restore;
    private readonly uint _previousAttributes;

    public bool Enabled { get; }

    public TokenPrivilege(string name)
    {
        if (!Native.LookupPrivilegeValue(null, name, out _luid)) return;
        if (!Native.OpenProcessToken(Native.GetCurrentProcess(), Native.TOKEN_ADJUST_PRIVILEGES | Native.TOKEN_QUERY, out var token)) return;
        try
        {
            var tp = new Native.TOKEN_PRIVILEGES_1 { PrivilegeCount = 1, Luid = _luid, Attributes = Native.SE_PRIVILEGE_ENABLED };
            if (!Native.AdjustTokenPrivilegesWithPrevious(token, false, ref tp, (uint)Marshal.SizeOf<Native.TOKEN_PRIVILEGES_1>(), out var previous, out _))
                return;
            // "Succeeds" when the privilege isn't in the token at all; that is this error.
            if (Marshal.GetLastPInvokeError() == Native.ERROR_NOT_ALL_ASSIGNED) return;
            Enabled = true;
            // PrivilegeCount 0 = it was already on, nothing to put back.
            _restore = previous.PrivilegeCount == 1;
            _previousAttributes = previous.Attributes;
        }
        finally { Native.CloseHandle(token); }
    }

    public void Dispose()
    {
        if (!_restore) return;
        if (!Native.OpenProcessToken(Native.GetCurrentProcess(), Native.TOKEN_ADJUST_PRIVILEGES | Native.TOKEN_QUERY, out var token)) return;
        try
        {
            var tp = new Native.TOKEN_PRIVILEGES_1 { PrivilegeCount = 1, Luid = _luid, Attributes = _previousAttributes };
            Native.AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally { Native.CloseHandle(token); }
    }
}
