using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Spruce.Client.Update;
using Spruce.Presentation.Services;

namespace Spruce.Client.Tests;

/// <summary>The auto-update path (docs/RELEASE.md §Auto-update): feed reading, version order, and the two checks every
/// download must pass (SHA-256 from the release's sums file, ECDSA signature over file name + version + hash) before
/// anything is run. All over an in-memory HTTP handler; nothing touches the network.</summary>
public sealed class UpdateServiceTests : IDisposable
{
    private const string Feed = "https://api.github.com/repos/example/cmw/releases/latest";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-update-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose()
    {
        _key.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- fixtures ----

    private sealed class FakeHttp : HttpMessageHandler
    {
        public readonly Dictionary<string, Func<HttpResponseMessage>> Routes = new(StringComparer.Ordinal);
        public readonly List<string> Requested = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Requested.Add(url);
            Assert.False(string.IsNullOrEmpty(request.Headers.UserAgent.ToString()), "GitHub's API needs a User-Agent");
            return Task.FromResult(Routes.TryGetValue(url, out var r) ? r() : new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        public void Bytes(string url, byte[] body) => Routes[url] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        public void Text(string url, string body) => Bytes(url, Encoding.UTF8.GetBytes(body));
    }

    private sealed record Release(string Version, byte[] Installer, string Sums, string Sig, string Arch = "x64")
    {
        public string Name => UpdateOptions.InstallerName(Version, Arch);
        public string Base => $"https://github.com/example/cmw/releases/download/v{Version}/";
    }

    private Release MakeRelease(string version, string arch = "x64", byte[]? installer = null, string? signVersion = null, string? signName = null)
    {
        installer ??= RandomNumberGenerator.GetBytes(4096);
        var name = UpdateOptions.InstallerName(version, arch);
        var hash = Convert.ToHexStringLower(SHA256.HashData(installer));
        var sums = $"{hash}  {name}\n{new string('0', 64)}  SomethingElse.txt\n";
        var sig = UpdateSignature.Sign(signName ?? name, signVersion ?? version, hash, _key);
        return new Release(version, installer, sums, sig, arch);
    }

    private static string FeedJson(Release r, bool prerelease = false, bool draft = false, bool includeSig = true, string? tag = null) =>
        JsonSerializer.Serialize(new
        {
            tag_name = tag ?? "v" + r.Version,
            name = "Clean My Windows " + r.Version,
            body = "- fixed things",
            html_url = $"https://github.com/example/cmw/releases/tag/v{r.Version}",
            published_at = "2026-12-07T10:00:00Z",
            draft,
            prerelease,
            assets = new List<object>
            {
                new { name = r.Name, browser_download_url = r.Base + r.Name, size = r.Installer.Length },
                new { name = "SHA256SUMS.txt", browser_download_url = r.Base + "SHA256SUMS.txt", size = r.Sums.Length },
            }.Concat(includeSig ? new object[] { new { name = r.Name + ".sig", browser_download_url = r.Base + r.Name + ".sig", size = r.Sig.Length } } : []),
        });

    private (GitHubUpdateService Service, FakeHttp Http, List<(string Path, string Args)> Started) Make(Release? r, string current = "0.1.0",
        string arch = "x64", Action<FakeHttp>? tweak = null)
    {
        var http = new FakeHttp();
        if (r is not null)
        {
            http.Text(Feed, FeedJson(r));
            http.Bytes(r.Base + r.Name, r.Installer);
            http.Text(r.Base + "SHA256SUMS.txt", r.Sums);
            http.Text(r.Base + r.Name + ".sig", r.Sig);
        }
        tweak?.Invoke(http);
        var started = new List<(string, string)>();
        var options = new UpdateOptions
        {
            FeedUrl = new Uri(Feed), PublicKey = _key.ExportSubjectPublicKeyInfo(), Architecture = arch,
            CurrentVersion = current, DownloadDirectory = _dir,
        };
        return (new GitHubUpdateService(new HttpClient(http), options, (p, a) => started.Add((p, a))), http, started);
    }

    // ---- check ----

    [Fact]
    public async Task A_newer_release_with_all_assets_is_offered()
    {
        var r = MakeRelease("0.2.0");
        var (svc, _, _) = Make(r);
        var check = await svc.CheckAsync(default);
        Assert.Equal(UpdateCheckStatus.Available, check.Status);
        var u = check.Update!;
        Assert.Equal("0.2.0", u.Version);
        Assert.Equal("CleanMyWindows-0.2.0-x64-setup.exe", u.InstallerName);
        Assert.Equal(r.Installer.Length, u.InstallerBytes);
        Assert.Equal("- fixed things", u.Notes);
    }

    [Theory]
    [InlineData("0.2.0", "0.2.0")]
    [InlineData("0.1.9", "0.2.0")]
    [InlineData("0.2.0-beta.1", "0.2.0")]
    public async Task Same_or_older_is_up_to_date(string release, string current)
    {
        var (svc, _, _) = Make(MakeRelease(release), current);
        Assert.Equal(UpdateCheckStatus.UpToDate, (await svc.CheckAsync(default)).Status);
    }

    [Fact]
    public async Task Prereleases_and_drafts_are_ignored()
    {
        var r = MakeRelease("0.3.0");
        var (svc, http, _) = Make(r);
        http.Text(Feed, FeedJson(r, prerelease: true));
        Assert.Equal(UpdateCheckStatus.UpToDate, (await svc.CheckAsync(default)).Status);
        http.Text(Feed, FeedJson(r, draft: true));
        Assert.Equal(UpdateCheckStatus.UpToDate, (await svc.CheckAsync(default)).Status);
    }

    [Fact]
    public async Task A_private_or_missing_feed_is_unavailable_not_an_exception()
    {
        var (svc, _, _) = Make(null);
        var check = await svc.CheckAsync(default);
        Assert.Equal(UpdateCheckStatus.FeedUnavailable, check.Status);
        Assert.Contains("private", check.Message);
    }

    [Fact]
    public async Task Garbage_feed_is_unavailable()
    {
        var (svc, _, _) = Make(null, tweak: h => h.Text(Feed, "<html>not json</html>"));
        Assert.Equal(UpdateCheckStatus.FeedUnavailable, (await svc.CheckAsync(default)).Status);
    }

    [Fact]
    public async Task A_release_without_this_architectures_installer_or_signature_is_not_offered()
    {
        var r = MakeRelease("0.2.0");
        var (svc, _, _) = Make(r, arch: "arm64");
        Assert.Equal(UpdateCheckStatus.FeedUnavailable, (await svc.CheckAsync(default)).Status);

        var (svc2, http2, _) = Make(r);
        http2.Text(Feed, FeedJson(r, includeSig: false));
        Assert.Equal(UpdateCheckStatus.FeedUnavailable, (await svc2.CheckAsync(default)).Status);
    }

    [Theory]
    [InlineData("v0.2.0/../../x")]
    [InlineData("latest")]
    [InlineData("v1.2")]
    public async Task A_tag_that_is_not_a_plain_version_is_refused(string tag)
    {
        var r = MakeRelease("0.2.0");
        var (svc, http, _) = Make(r);
        http.Text(Feed, FeedJson(r, tag: tag));
        Assert.Equal(UpdateCheckStatus.FeedUnavailable, (await svc.CheckAsync(default)).Status);
    }

    // ---- download and verify ----

    [Fact]
    public async Task A_genuine_installer_downloads_verifies_and_launches_locked()
    {
        var r = MakeRelease("0.2.0");
        var (svc, _, started) = Make(r);
        var u = (await svc.CheckAsync(default)).Update!;
        var progress = new List<double>();
        using var v = await svc.DownloadAsync(u, new SyncProgress(progress.Add), default);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(r.Installer)), v.Sha256);
        Assert.Equal(r.Installer, File.ReadAllBytes(v.InstallerPath)); // read sharing is allowed
        Assert.Equal(1, progress[^1]);
        if (OperatingSystem.IsWindows())
            Assert.Throws<IOException>(() => File.WriteAllBytes(v.InstallerPath, [1])); // nobody can swap it before launch

        svc.LaunchInstaller(v);
        var (path, args) = Assert.Single(started);
        Assert.Equal(v.InstallerPath, path);
        Assert.Contains("/SILENT", args);
        Assert.Contains(UpdateOptions.RelaunchSwitch, args); // setup starts the app again (UpdateRelaunchTests)
        Assert.Throws<InvalidOperationException>(() => svc.LaunchInstaller(v)); // the lock is gone: no second run
    }

    [Fact]
    public async Task A_changed_installer_fails_the_checksum_and_is_deleted()
    {
        var r = MakeRelease("0.2.0");
        var (svc, http, started) = Make(r);
        var u = (await svc.CheckAsync(default)).Update!;
        var evil = (byte[])r.Installer.Clone();
        evil[100] ^= 0xFF;
        http.Bytes(r.Base + r.Name, evil);
        var e = await Assert.ThrowsAsync<UpdateVerificationException>(() => svc.DownloadAsync(u, null, default));
        Assert.Contains("checksum", e.Message);
        Assert.False(File.Exists(Path.Combine(_dir, "0.2.0", r.Name)));
        Assert.Empty(started);
    }

    [Fact]
    public async Task Matching_sums_but_a_signature_from_another_key_is_refused()
    {
        // Whoever controls the feed controls the sums file too; only the release key's signature counts.
        var r = MakeRelease("0.2.0");
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var forged = UpdateSignature.Sign(r.Name, r.Version, Convert.ToHexStringLower(SHA256.HashData(r.Installer)), other);
        var (svc, http, _) = Make(r);
        http.Text(r.Base + r.Name + ".sig", forged);
        var u = (await svc.CheckAsync(default)).Update!;
        var e = await Assert.ThrowsAsync<UpdateVerificationException>(() => svc.DownloadAsync(u, null, default));
        Assert.Contains("release key", e.Message);
        Assert.False(File.Exists(Path.Combine(_dir, "0.2.0", r.Name)));
    }

    [Fact]
    public async Task An_older_genuine_installer_relabelled_as_newer_is_refused()
    {
        // The genuine 0.1.5 installer and its genuine signature, served as "0.9.0": the signed statement names 0.1.5.
        var old = MakeRelease("0.1.5");
        var relabelled = MakeRelease("0.9.0", installer: old.Installer, signVersion: "0.1.5", signName: old.Name);
        var (svc, _, _) = Make(relabelled);
        var u = (await svc.CheckAsync(default)).Update!;
        await Assert.ThrowsAsync<UpdateVerificationException>(() => svc.DownloadAsync(u, null, default));
    }

    [Fact]
    public async Task An_arm64_installer_served_as_x64_is_refused()
    {
        var arm = MakeRelease("0.2.0", arch: "arm64");
        var asX64 = MakeRelease("0.2.0", installer: arm.Installer, signName: arm.Name);
        var (svc, _, _) = Make(asX64);
        var u = (await svc.CheckAsync(default)).Update!;
        await Assert.ThrowsAsync<UpdateVerificationException>(() => svc.DownloadAsync(u, null, default));
    }

    [Fact]
    public async Task Sums_without_the_installer_or_a_garbled_signature_are_refused()
    {
        var r = MakeRelease("0.2.0");
        var (svc, http, _) = Make(r);
        var u = (await svc.CheckAsync(default)).Update!;
        http.Text(r.Base + "SHA256SUMS.txt", $"{new string('a', 64)}  other.exe\n");
        await Assert.ThrowsAsync<UpdateVerificationException>(() => svc.DownloadAsync(u, null, default));

        http.Text(r.Base + "SHA256SUMS.txt", r.Sums);
        http.Text(r.Base + r.Name + ".sig", "not base64 !!");
        await Assert.ThrowsAsync<UpdateVerificationException>(() => svc.DownloadAsync(u, null, default));
    }

    [Fact]
    public async Task A_truncated_download_is_refused()
    {
        var r = MakeRelease("0.2.0");
        var (svc, http, _) = Make(r);
        var u = (await svc.CheckAsync(default)).Update!;
        http.Bytes(r.Base + r.Name, r.Installer[..1000]);
        await Assert.ThrowsAsync<UpdateVerificationException>(() => svc.DownloadAsync(u, null, default));
    }

    [Fact]
    public async Task Plain_http_release_files_are_refused()
    {
        var r = MakeRelease("0.2.0");
        var (svc, _, _) = Make(r);
        var u = (await svc.CheckAsync(default)).Update!;
        var insecure = u with { InstallerUrl = new Uri("http://example.com/" + r.Name) };
        await Assert.ThrowsAsync<UpdateVerificationException>(() => svc.DownloadAsync(insecure, null, default));
    }

    [Fact]
    public async Task A_version_or_name_that_could_leave_the_download_folder_is_refused()
    {
        var r = MakeRelease("0.2.0");
        var (svc, _, _) = Make(r);
        var u = (await svc.CheckAsync(default)).Update!;
        await Assert.ThrowsAsync<UpdateVerificationException>(() => svc.DownloadAsync(u with { Version = "..\\..\\x" }, null, default));
        await Assert.ThrowsAsync<UpdateVerificationException>(() => svc.DownloadAsync(u with { InstallerName = "..\\evil.exe" }, null, default));
    }

    // ---- pieces ----

    [Fact]
    public void The_embedded_release_public_key_is_a_P256_key()
    {
        using var k = ECDsa.Create();
        var spki = Convert.FromBase64String(UpdateOptions.ReleasePublicKey);
        k.ImportSubjectPublicKeyInfo(spki, out var read);
        Assert.Equal(spki.Length, read);
        Assert.Equal(256, k.KeySize);
    }

    [Fact]
    public void Statement_is_byte_exact_with_what_the_release_workflow_signs()
    {
        // .github/workflows/release.yml builds the same text; change both or neither.
        Assert.Equal("clean-my-windows-update/1\nfile: CleanMyWindows-0.2.0-x64-setup.exe\nversion: 0.2.0\nsha256: " + new string('a', 64) + "\n",
            UpdateSignature.Statement("CleanMyWindows-0.2.0-x64-setup.exe", "0.2.0", new string('A', 64)));
    }

    [Theory]
    [InlineData("v0.2.0", "0.2.0")]
    [InlineData("0.2.0+abc123", "0.2.0")]
    [InlineData("v1.0.0-rc.1", "1.0.0-rc.1")]
    [InlineData("v01.0.0", null)]
    [InlineData("1.0", null)]
    [InlineData("1.0.0/..", null)]
    [InlineData("", null)]
    public void Versions_normalize(string input, string? expected) => Assert.Equal(expected, UpdateVersion.Normalize(input));

    [Theory]
    [InlineData("0.10.0", "0.9.9", 1)]
    [InlineData("1.0.0", "1.0.0-rc.1", 1)]
    [InlineData("1.0.0-rc.2", "1.0.0-rc.10", -1)]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1", -1)]
    [InlineData("1.0.0-beta", "1.0.0-alpha", 1)]
    [InlineData("2.0.0", "2.0.0", 0)]
    public void Versions_order_semantically(string a, string b, int sign) => Assert.Equal(sign, Math.Sign(UpdateVersion.Compare(a, b)));

    [Fact]
    public void Sums_file_lookup_is_exact()
    {
        var h1 = new string('a', 64);
        var h2 = new string('b', 64);
        Assert.Equal(h1, UpdateSignature.FindSha256($"{h1}  a.exe\r\n{h2} *b.exe\n", "a.exe"));
        Assert.Equal(h2, UpdateSignature.FindSha256($"{h1}  a.exe\n{h2} *b.exe\n", "b.exe"));
        Assert.Null(UpdateSignature.FindSha256($"{h1}  a.exe.bak\n", "a.exe"));
        Assert.Null(UpdateSignature.FindSha256($"{h1}  a.exe\n{h2}  a.exe\n", "a.exe")); // contradictory
    }

    [Fact]
    public void Feed_override_file_accepts_https_only()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "update.json");
        File.WriteAllText(path, """{"feedUrl":"https://api.github.com/repos/someone/releases-only/releases/latest"}""");
        Assert.Equal("api.github.com", UpdateOptions.FromSettingsFile(path)?.Host);
        File.WriteAllText(path, """{"feedUrl":"http://example.com/feed"}""");
        Assert.Null(UpdateOptions.FromSettingsFile(path));
        File.WriteAllText(path, "not json");
        Assert.Null(UpdateOptions.FromSettingsFile(path));
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
