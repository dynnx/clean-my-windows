using System.IO.Compression;
using System.Text;
using Spruce.Core.IO;

namespace Spruce.Core.SpaceLens;

/// <summary>
/// A built Space Lens tree as compact bytes, for the helper's whole-drive scan (it reads the drive's file table as
/// SYSTEM and hands the finished tree to the app). Brotli over a pre-order list of nodes: flags (1 folder, 2 "other"
/// bucket), the name (UTF-8, length first), size, file count, child count; numbers as unsigned LEB128. Names only:
/// paths are rebuilt from the root the app asked for, so nothing in the bytes can point outside it.
/// <see cref="Encode"/> drops the deepest levels until the result fits <c>maxBytes</c> (a folder cut off keeps its
/// size and file count, without children); <see cref="Decode"/> refuses anything malformed or oversized.
/// </summary>
public static class LensTreeCodec
{
    private static ReadOnlySpan<byte> Magic => "SLT1"u8;
    private const byte FlagDirectory = 1, FlagOther = 2;

    /// <summary>Limits on what <see cref="Decode"/> accepts.</summary>
    public const int MaxNodes = 2_000_000, MaxDepth = 64, MaxDecodedBytes = 128 * 1024 * 1024;

    /// <summary>The tree, levels deeper than <paramref name="maxDepth"/> left out, and smaller if needed to fit
    /// <paramref name="maxBytes"/> (down to the root's own children; then it throws).</summary>
    public static byte[] Encode(DirectoryNode root, int maxBytes, int maxDepth = MaxDepth)
    {
        for (var depth = Math.Min(maxDepth, MaxDepth); depth >= 1; depth--)
        {
            var bytes = EncodeAt(root, depth);
            if (bytes.Length <= maxBytes) return bytes;
            depth = Math.Min(depth, Depth(root)); // nothing to gain from levels the tree doesn't have
        }
        throw new InvalidOperationException("The tree doesn't fit even one level deep.");
    }

    private static int Depth(DirectoryNode n)
    {
        var d = 0;
        foreach (var c in n.Children) d = Math.Max(d, Depth(c) + 1);
        return d;
    }

    private static byte[] EncodeAt(DirectoryNode root, int depth)
    {
        var raw = new MemoryStream();
        raw.Write(Magic);
        var stack = new Stack<(DirectoryNode Node, int Level)>();
        stack.Push((root, 0));
        while (stack.Count > 0)
        {
            var (n, level) = stack.Pop();
            var children = level < depth ? n.Children : [];
            raw.WriteByte((byte)((n.IsDirectory ? FlagDirectory : 0) | (n.IsOther ? FlagOther : 0)));
            var name = Encoding.UTF8.GetBytes(n.Name);
            WriteVar(raw, (ulong)name.Length);
            raw.Write(name);
            WriteVar(raw, (ulong)Math.Max(0, n.SizeBytes));
            WriteVar(raw, (ulong)Math.Max(0, n.FileCount));
            WriteVar(raw, (ulong)children.Count);
            for (var i = children.Count - 1; i >= 0; i--) stack.Push((children[i], level + 1));
        }
        var packed = new MemoryStream();
        using (var brotli = new BrotliStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            brotli.Write(raw.GetBuffer(), 0, (int)raw.Length);
        return packed.ToArray();
    }

    /// <summary>The tree under <paramref name="rootPath"/> (a normalized folder path), or
    /// <see cref="InvalidDataException"/> when the bytes are not a well-formed tree.</summary>
    public static DirectoryNode Decode(byte[] data, string rootPath)
    {
        byte[] raw;
        try
        {
            using var brotli = new BrotliStream(new MemoryStream(data, writable: false), CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            int n;
            while ((n = brotli.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + n > MaxDecodedBytes) throw new InvalidDataException("The tree is too large.");
                output.Write(buffer, 0, n);
            }
            raw = output.ToArray();
        }
        catch (Exception e) when (e is (IOException or InvalidOperationException) and not InvalidDataException)
        {
            throw new InvalidDataException("The tree isn't valid Brotli data.", e);
        }

        var r = new Reader(raw);
        if (raw.Length < 4 || !raw.AsSpan(0, 4).SequenceEqual(Magic)) throw new InvalidDataException("Not a Space Lens tree.");
        r.At = 4;
        var nodes = 0;
        var root = ReadNode(ref r, rootPath, isRoot: true, out var rootChildren, ref nodes);
        if (!root.IsDirectory) throw new InvalidDataException("The tree's root isn't a folder.");
        var stack = new Stack<(DirectoryNode Node, long Left, List<DirectoryNode> Kids, int Level)>();
        stack.Push((root, rootChildren, new List<DirectoryNode>((int)Math.Min(rootChildren, 64)), 0));
        while (stack.Count > 0)
        {
            var top = stack.Pop();
            if (top.Left == 0)
            {
                top.Node.Children = top.Kids;
                continue;
            }
            stack.Push(top with { Left = top.Left - 1 });
            if (top.Level + 1 > MaxDepth) throw new InvalidDataException("The tree is too deep.");
            var child = ReadNode(ref r, top.Node.Path, isRoot: false, out var kids, ref nodes);
            top.Kids.Add(child);
            if (kids > 0 && !child.IsDirectory) throw new InvalidDataException("A file has children.");
            if (kids > 0 && child.IsOther) throw new InvalidDataException("An \"other\" bucket has children.");
            stack.Push((child, kids, new List<DirectoryNode>((int)Math.Min(kids, 64)), top.Level + 1));
        }
        if (r.At != raw.Length) throw new InvalidDataException("Bytes after the end of the tree.");
        return root;
    }

    private static DirectoryNode ReadNode(ref Reader r, string parentPath, bool isRoot, out long children, ref int nodes)
    {
        if (++nodes > MaxNodes) throw new InvalidDataException("The tree has too many nodes.");
        var flags = r.Byte();
        if ((flags & ~(FlagDirectory | FlagOther)) != 0) throw new InvalidDataException("Unknown node flags.");
        var nameLength = r.Var(1024);
        var name = Encoding.UTF8.GetString(r.Bytes((int)nameLength));
        var size = (long)r.Var(long.MaxValue);
        var files = (long)r.Var(long.MaxValue);
        children = (long)r.Var(MaxNodes);
        var isOther = (flags & FlagOther) != 0;
        string path;
        if (isRoot) path = parentPath;
        else if (isOther) path = parentPath;
        else
        {
            if (name.Length == 0 || name.Contains('\\') || name.Contains('/') || name is "." or ".."
                || !WinPath.TryNormalize(WinPath.Combine(parentPath, name), out path)
                || !WinPath.IsStrictlyUnder(path, parentPath))
                throw new InvalidDataException("A node has a name that isn't one path segment.");
        }
        return new DirectoryNode
        {
            Name = isRoot ? (WinPath.IsRoot(parentPath) ? parentPath : WinPath.FileName(parentPath)) : name,
            Path = path,
            IsDirectory = (flags & FlagDirectory) != 0,
            IsOther = isOther,
            SizeBytes = size,
            FileCount = files,
        };
    }

    private static void WriteVar(Stream s, ulong v)
    {
        while (v >= 0x80)
        {
            s.WriteByte((byte)(v | 0x80));
            v >>= 7;
        }
        s.WriteByte((byte)v);
    }

    private struct Reader(byte[] data)
    {
        public int At;

        public byte Byte() => At < data.Length ? data[At++] : throw new InvalidDataException("The tree ends early.");

        public ReadOnlySpan<byte> Bytes(int n)
        {
            if (n < 0 || At + n > data.Length) throw new InvalidDataException("The tree ends early.");
            var s = data.AsSpan(At, n);
            At += n;
            return s;
        }

        public ulong Var(ulong max)
        {
            ulong v = 0;
            for (var shift = 0; shift < 64; shift += 7)
            {
                var b = Byte();
                v |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return v <= max ? v : throw new InvalidDataException("A number in the tree is out of range.");
            }
            throw new InvalidDataException("A number in the tree is too long.");
        }
    }
}
