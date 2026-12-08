namespace Spruce.Core.IO;

// Two small additions beside the shared IFileSystem contract (which is frozen while other lanes code against it).
// Spruce.Windows can use the Physical* classes below as they are: they are plain .NET, no Windows-only API.

/// <summary>Opens a file's bytes for reading (duplicate hashing). Null when the file can't be opened.</summary>
public interface IFileReader
{
    Stream? OpenRead(string path);
}

/// <summary>Tells whether a path is a reparse point (symlink, junction, mount point, cloud placeholder).</summary>
public interface IReparsePointProbe
{
    /// <summary>True for a reparse point. Must answer true when unsure (fail closed); false for a missing path.</summary>
    bool IsReparsePoint(string path);
}

/// <summary>The file system's identity for a file (volume serial number and file id): every hard link to one file has the
/// same identity, so two paths with it are one file, not two copies.</summary>
public readonly record struct FileIdentity(ulong Volume, UInt128 Id);

/// <summary>Reads a file's identity (Windows: GetFileInformationByHandleEx FileIdInfo). Null when it can't be read.</summary>
public interface IFileIdProbe
{
    FileIdentity? IdentityOf(string path);
}

public sealed class PhysicalFileReader : IFileReader
{
    public static readonly PhysicalFileReader Instance = new();

    public Stream? OpenRead(string path)
    {
        try
        {
            return new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.ReadWrite | FileShare.Delete,
                Options = FileOptions.SequentialScan,
                BufferSize = 0,
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }
}

public sealed class PhysicalReparsePointProbe : IReparsePointProbe
{
    public static readonly PhysicalReparsePointProbe Instance = new();

    public bool IsReparsePoint(string path)
    {
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return false;
            return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch
        {
            return true; // can't tell: treat as a link and leave it alone
        }
    }
}
