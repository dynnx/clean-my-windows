namespace Spruce.Ipc;

/// <summary>Per-op facts the server enforces.</summary>
public static class OpInfo
{
    /// <summary>Ops that change the machine (or are heavy enough to serialize). Only one runs at a time across all clients.</summary>
    public static bool IsMutating(HelperRequest request) => request switch
    {
        ApplyTweaksRequest or UndoRunRequest or UndoTweakRequest or CleanJunkRequest or RunMaintenanceRequest
            or CreateRestorePointRequest or DefenderScanRequest or RemoveThreatsRequest or RemoveAppxRequest
            or ReinstallAppxRequest or TrimStandbyMemoryRequest => true,
        _ => false,
    };

    /// <summary>The wire name ("op") of a message type.</summary>
    public static string OpName(HelperMessage message) => IpcSerializer.OpNameOf(message.GetType());
}
