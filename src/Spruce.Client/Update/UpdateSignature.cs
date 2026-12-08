using System.Security.Cryptography;
using System.Text;

namespace Spruce.Client.Update;

/// <summary>
/// The detached release signature (docs/RELEASE.md §Auto-update). The release workflow signs, with an ECDSA P-256 key kept
/// as the GitHub secret UPDATE_SIGNING_KEY_PEM, this exact statement (UTF-8, every line ending in "\n"):
/// <code>
/// clean-my-windows-update/1
/// file: CleanMyWindows-0.2.0-x64-setup.exe
/// version: 0.2.0
/// sha256: 3f5c...(64 lowercase hex digits)
/// </code>
/// and publishes the signature (SHA-256, IEEE P1363 r||s, 64 bytes) base64-encoded as <c>&lt;installer&gt;.sig</c>.
/// Signing the statement rather than the bare file binds the version and the file name too: an older genuine installer
/// can't be passed off as a newer version, nor an arm64 build as the x64 one.
/// </summary>
public static class UpdateSignature
{
    public const string Header = "clean-my-windows-update/1";

    public static string Statement(string fileName, string version, string sha256Hex) =>
        $"{Header}\nfile: {fileName}\nversion: {version}\nsha256: {sha256Hex.ToLowerInvariant()}\n";

    /// <summary>True only when <paramref name="signatureBase64"/> is a valid signature of the statement by the key in
    /// <paramref name="publicKeySpki"/> (DER SubjectPublicKeyInfo of a P-256 key). Any malformed input is false.</summary>
    public static bool Verify(string fileName, string version, string sha256Hex, string signatureBase64, ReadOnlySpan<byte> publicKeySpki)
    {
        byte[] signature;
        try { signature = Convert.FromBase64String(signatureBase64.Trim()); }
        catch (FormatException) { return false; }
        if (signature.Length != 64) return false;
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKeySpki, out var read);
            if (read != publicKeySpki.Length || key.KeySize != 256) return false;
            var data = Encoding.UTF8.GetBytes(Statement(fileName, version, sha256Hex));
            return key.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Signs a statement (tests and tools only; the real key lives in CI).</summary>
    public static string Sign(string fileName, string version, string sha256Hex, ECDsa privateKey) =>
        Convert.ToBase64String(privateKey.SignData(Encoding.UTF8.GetBytes(Statement(fileName, version, sha256Hex)),
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    /// <summary>Finds a file's SHA-256 in a sums file (<c>sha256sum</c> format: "&lt;hex&gt;  &lt;name&gt;", or " *&lt;name&gt;").
    /// Null when the file isn't listed, or listed twice with different sums.</summary>
    public static string? FindSha256(string sumsFile, string fileName)
    {
        string? found = null;
        foreach (var raw in sumsFile.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length < 66 || line[64] != ' ') continue;
            var hex = line[..64];
            if (!hex.All(Uri.IsHexDigit)) continue;
            var name = line[65..].TrimStart(' ');
            if (name.StartsWith('*')) name = name[1..];
            if (!string.Equals(name, fileName, StringComparison.Ordinal)) continue;
            hex = hex.ToLowerInvariant();
            if (found is not null && found != hex) return null;
            found = hex;
        }
        return found;
    }
}
