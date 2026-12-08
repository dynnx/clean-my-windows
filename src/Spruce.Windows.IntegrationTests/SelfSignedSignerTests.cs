using Spruce.Helper;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>Runs only when SPRUCE_SIGNING_FIXTURES names a folder of test-signed files (the Release integration job in
/// .github/workflows/windows-integration.yml makes it with tools/release/make-signing-fixtures.ps1); skipped elsewhere.</summary>
public sealed class SigningFixturesFactAttribute : FactAttribute
{
    public const string Variable = "SPRUCE_SIGNING_FIXTURES";

    public SigningFixturesFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only.";
        else if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable))) Skip = $"{Variable} is not set (made by the Release integration job).";
    }
}

/// <summary>
/// The free release path (docs/HELPER.md §4.1): the helper and the app are signed with one self-signed certificate.
/// Windows can't chain it to a trusted root, so the helper accepts WinVerifyTrust's "untrusted root" verdict only when it
/// is itself self-signed, and then pins the signing key. Fixtures (all copies of one unsigned exe):
///   signed-a1.exe, signed-a2.exe  signed with certificate A (two signing runs)
///   signed-b.exe                  signed with certificate B: same subject name, another key
///   tampered-a.exe                signed with A, then one byte of code changed
///   unsigned.exe                  not signed
/// </summary>
public sealed class SelfSignedSignerTests(ITestOutputHelper output)
{
    private static string Fixture(string name) =>
        Path.Combine(Environment.GetEnvironmentVariable(SigningFixturesFactAttribute.Variable)!, name);

    [SigningFixturesFact]
    public void The_signer_is_pinned_by_key_not_by_name()
    {
        var a1 = ClientVerifier.SignerIdentity(Fixture("signed-a1.exe"));
        var a2 = ClientVerifier.SignerIdentity(Fixture("signed-a2.exe"));
        var b = ClientVerifier.SignerIdentity(Fixture("signed-b.exe"));
        output.WriteLine($"A: {a1}\nB: {b}");
        Assert.NotNull(a1);
        Assert.NotNull(b);
        Assert.StartsWith(ClientVerifier.SelfSignedPrefix + "spki:", a1);
        Assert.True(ClientVerifier.IsSelfSigned(a1));
        Assert.True(ClientVerifier.SameSigner(a1, a2!));
        Assert.False(ClientVerifier.SameSigner(a1, b), "a certificate with the same name but another key must not match");
        Assert.Null(ClientVerifier.SignerIdentity(Fixture("unsigned.exe")));
    }

    [SigningFixturesFact]
    public void Untrusted_root_counts_only_when_the_helper_is_self_signed()
    {
        Assert.True(ClientVerifier.AuthenticodeValid(Fixture("signed-a1.exe"), allowUntrustedRoot: true));
        Assert.True(ClientVerifier.AuthenticodeValid(Fixture("signed-b.exe"), allowUntrustedRoot: true)); // valid signature; the key pin refuses it
        Assert.False(ClientVerifier.AuthenticodeValid(Fixture("signed-a1.exe"), allowUntrustedRoot: false));
    }

    [SigningFixturesFact]
    public void A_changed_or_unsigned_file_fails_even_with_untrusted_root_allowed()
    {
        Assert.False(ClientVerifier.AuthenticodeValid(Fixture("tampered-a.exe"), allowUntrustedRoot: true));
        Assert.False(ClientVerifier.AuthenticodeValid(Fixture("unsigned.exe"), allowUntrustedRoot: true));
    }

    [SigningFixturesFact]
    public void A_Microsoft_signed_client_does_not_match_a_self_signed_helper()
    {
        var dotnet = Environment.ProcessPath!;
        var ms = ClientVerifier.SignerIdentity(dotnet);
        var a = ClientVerifier.SignerIdentity(Fixture("signed-a1.exe"))!;
        if (ms is null) { output.WriteLine($"{dotnet} is unsigned here; nothing to compare."); return; }
        Assert.False(ClientVerifier.IsSelfSigned(ms));
        Assert.False(ClientVerifier.SameSigner(ms, a));
    }
}
