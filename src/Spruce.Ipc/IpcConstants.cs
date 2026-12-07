namespace Spruce.Ipc;

/// <summary>Fixed numbers of protocol v1. Changing any of them is a protocol change: bump <see cref="ProtocolVersion"/> and the pipe name.</summary>
public static class IpcConstants
{
    /// <summary>Name of the helper's named pipe (\\.\pipe\Spruce.Helper.v1).</summary>
    public const string PipeName = "Spruce.Helper.v1";

    /// <summary>The helper's Windows service name. The client checks the pipe's server process is this service.</summary>
    public const string ServiceName = "SpruceHelper";

    public const int ProtocolVersion = 1;

    /// <summary>Largest frame either side will ever accept (4 MB). Results such as a junk scan list are capped by this.</summary>
    public const int MaxFrameBytes = 4 * 1024 * 1024;

    /// <summary>Largest frame the helper accepts from a client. Requests only carry ids, so 256 KB is generous.</summary>
    public const int MaxRequestFrameBytes = 256 * 1024;

    /// <summary>Size of the little-endian length prefix in front of every frame.</summary>
    public const int HeaderBytes = 4;
}
