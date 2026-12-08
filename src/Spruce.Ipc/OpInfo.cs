namespace Spruce.Ipc;

/// <summary>Who may use an operation, as the helper enforces it. Per-item rules (tweak risk, HKCU-only steps, scan
/// tokens bound to the scanning account) come on top of this.</summary>
public enum OpAccess
{
    /// <summary>Any verified caller.</summary>
    AnyCaller,
    /// <summary>Any verified caller, but only on what their own account made (runs, holds); an administrator reaches
    /// everyone's. Someone else's item answers notFound, so its existence isn't revealed.</summary>
    OwnOrAdmin,
    /// <summary>Only a caller whose account is in Administrators (elevated or not).</summary>
    AdminOnly,
    /// <summary>Only an administrator whose client is elevated (went through a UAC prompt).</summary>
    ElevatedAdminOnly,
}

/// <summary>Per-op facts the server enforces.</summary>
public static class OpInfo
{
    /// <summary>Ops that change the machine (or are heavy enough to serialize). Only one runs at a time across all clients.
    /// A Defender scan is not one: a full scan takes hours, and any caller may start one, so holding the change lock for
    /// it would leave every administrator's changes "busy" (the helper runs one scan at a time on its own lock).</summary>
    public static bool IsMutating(HelperRequest request) => request switch
    {
        ApplyTweaksRequest or UndoRunRequest or UndoTweakRequest or CleanJunkRequest or RunMaintenanceRequest
            or CreateRestorePointRequest or RemoveThreatsRequest or RemoveAppxRequest
            or ReinstallAppxRequest or TrimStandbyMemoryRequest or RestoreHoldingRequest
            or SetDnsRequest or SetCoreParkingRequest or WriteHostsRequest or FixRegistryRequest or DeleteOldShadowCopiesRequest
            or OptimizeDriveRequest or ScheduleCheckDiskRequest => true,
        _ => false,
    };

    /// <summary>Admin needs per op (docs/HELPER.md §3). The handlers enforce these; this table is what the UI reads to
    /// decide what to offer a standard account.</summary>
    public static OpAccess Access(HelperRequest request) => request switch
    {
        ListRunsRequest or UndoRunRequest or UndoTweakRequest or ListHoldingsRequest or RestoreHoldingRequest => OpAccess.OwnOrAdmin,
        RunMaintenanceRequest => OpAccess.AdminOnly,
        // The audit log names every account's requests and programs.
        ExportDiagnosticsRequest => OpAccess.AdminOnly,
        // Removes files from every account's profile as SYSTEM (polish plan 0.7).
        RemoveThreatsRequest => OpAccess.ElevatedAdminOnly,
        // Lists every file name on the drive, other accounts' included (read as SYSTEM from the raw volume).
        LensVolumeRequest => OpAccess.ElevatedAdminOnly,
        // My Tools: machine-wide settings (DNS of every adapter, the power plan, the hosts file), the registry cleaner and
        // shadow copies change Windows for every account, so they need a caller who went through a UAC prompt.
        SetDnsRequest or SetCoreParkingRequest or WriteHostsRequest or ScanRegistryRequest or FixRegistryRequest
            or DeleteOldShadowCopiesRequest => OpAccess.ElevatedAdminOnly,
        // Drive tools: defrag/TRIM a volume or mark it for a check at the next start (as the maintenance jobs that change
        // machine state: an administrator who went through a UAC prompt).
        OptimizeDriveRequest or ScheduleCheckDiskRequest => OpAccess.ElevatedAdminOnly,
        // WMI's Win32_ShadowCopy only answers administrators.
        ListShadowCopiesRequest => OpAccess.AdminOnly,
        _ => OpAccess.AnyCaller,
    };

    /// <summary>The wire name ("op") of a message type.</summary>
    public static string OpName(HelperMessage message) => IpcSerializer.OpNameOf(message.GetType());
}
