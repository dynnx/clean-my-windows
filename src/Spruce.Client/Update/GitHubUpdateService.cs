using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Spruce.Presentation.Services;

namespace Spruce.Client.Update;

/// <summary>
/// <see cref="IUpdateService"/> over a GitHub Releases feed (docs/RELEASE.md §Auto-update).
///  1. Check: GET the feed (GitHub's "latest release" JSON). Drafts and prereleases are ignored. An update is offered only
///     when the release version is newer than the running one and it has this architecture's installer, the
///     <c>SHA256SUMS.txt</c> file and the installer's <c>.sig</c>.
///  2. Download: the installer goes to %LocalAppData%\Clean My Windows\updates\&lt;version&gt;\. It is then opened with read sharing
///     only (nobody can change, rename or delete it while the handle is open), hashed through that handle, and must match
///     both the sums file and the ECDSA signature over (file name, version, SHA-256) made by the release key whose public
///     half is built into the app. Any mismatch deletes the file and throws.
///  3. Launch: the still-locked file is started (Windows asks for administrator approval); the lock is let go only once
///     the installer process exists, and a running image can't be changed.
/// The feed itself is not trusted: a wrong or hostile feed can at most make the check say "update available" for a
/// download that then fails verification.
/// </summary>
public sealed class GitHubUpdateService : IUpdateService
{
    private const long MaxFeedBytes = 1 << 20;
    private const long MaxSumsBytes = 64 * 1024;
    private const long MaxSignatureBytes = 4 * 1024;
    private static readonly ProductInfoHeaderValue Agent = new("CleanMyWindows-Updater", "1");

    private readonly HttpClient _http;
    private readonly UpdateOptions _options;
    private readonly Action<string, string> _start;

    /// <param name="start">Starts the installer (path, arguments). Default: shell execute, so the installer's
    /// administrator manifest brings up the UAC prompt.</param>
    public GitHubUpdateService(HttpClient http, UpdateOptions options, Action<string, string>? start = null)
    {
        _http = http;
        _options = options;
        _start = start ?? StartElevated;
    }

    /// <summary>The app's instance: one HttpClient that follows the GitHub download redirects (https only).</summary>
    public static GitHubUpdateService Create(ClientOptions client) =>
        new(new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5, AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromMinutes(10) }, UpdateOptions.Resolve(client));

    public string CurrentVersion => _options.CurrentVersion;

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, _options.FeedUrl);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            req.Headers.UserAgent.Add(Agent);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return Unavailable("No published release was found. The release feed may be private or empty.");
            if (!resp.IsSuccessStatusCode)
                return Unavailable($"The update server answered {(int)resp.StatusCode}. Try again later.");
            var bytes = await ReadCappedAsync(resp, MaxFeedBytes, ct).ConfigureAwait(false);
            doc = JsonDocument.Parse(bytes);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException or InvalidDataException)
        {
            return Unavailable("Couldn't reach the update server. Check your connection and try again.");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Unavailable("The update feed isn't in the expected format.");
            if (Bool(root, "draft") || Bool(root, "prerelease"))
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, "You have the latest version.");
            var version = UpdateVersion.Normalize(Str(root, "tag_name"));
            if (version is null) return Unavailable("The latest release has no version number Clean My Windows understands.");
            if (!UpdateVersion.IsNewer(version, _options.CurrentVersion))
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, "You have the latest version.");

            var installerName = UpdateOptions.InstallerName(version, _options.Architecture);
            var installer = Asset(root, installerName);
            var sums = Asset(root, UpdateOptions.ChecksumsAsset);
            var sig = Asset(root, installerName + ".sig");
            if (installer is null || sums is null || sig is null)
                return Unavailable($"Version {version} is out, but its installer for this PC isn't complete on the server yet.");

            var page = UpdateOptions.Https(Str(root, "html_url")) ?? _options.FeedUrl;
            DateTimeOffset? published = root.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String
                && p.TryGetDateTimeOffset(out var when) ? when : null;
            var info = new UpdateInfo(version, Str(root, "name") is { Length: > 0 } n ? n : $"Clean My Windows {version}",
                Str(root, "body") ?? "", page, published, installerName, installer.Value.Url, installer.Value.Size, sums.Value.Url, sig.Value.Url);
            return new UpdateCheckResult(UpdateCheckStatus.Available, info, $"Version {version} is available.");
        }
    }

    public async Task<VerifiedUpdate> DownloadAsync(UpdateInfo update, IProgress<double>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(update);
        // The version and name come from the feed: they name a folder and a file here, so they are checked again.
        if (UpdateVersion.Normalize(update.Version) != update.Version
            || update.InstallerName != UpdateOptions.InstallerName(update.Version, _options.Architecture))
            throw new UpdateVerificationException("The update's version or file name isn't valid.");

        var sumsText = Encoding.UTF8.GetString(await GetCappedAsync(update.ChecksumsUrl, MaxSumsBytes, ct).ConfigureAwait(false));
        var expected = UpdateSignature.FindSha256(sumsText, update.InstallerName)
            ?? throw new UpdateVerificationException("The release's checksum list doesn't include this installer.");
        var signature = Encoding.ASCII.GetString(await GetCappedAsync(update.SignatureUrl, MaxSignatureBytes, ct).ConfigureAwait(false));

        var dir = Path.Combine(_options.DownloadDirectory, update.Version);
        Directory.CreateDirectory(dir);
        var final = Path.Combine(dir, update.InstallerName);
        var partial = final + ".partial";
        try
        {
            await DownloadFileAsync(update, partial, progress, ct).ConfigureAwait(false);
            File.Move(partial, final, overwrite: true);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }

        // Locked first, then hashed through the same handle: what is checked is what will run.
        var locked = new FileStream(final, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        try
        {
            var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(locked, ct).ConfigureAwait(false));
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(actual), Encoding.ASCII.GetBytes(expected)))
                throw new UpdateVerificationException("The downloaded installer doesn't match the release's checksum. It was deleted and not run.");
            if (!UpdateSignature.Verify(update.InstallerName, update.Version, actual, signature, _options.PublicKey))
                throw new UpdateVerificationException("The downloaded installer isn't signed by the Clean My Windows release key. It was deleted and not run.");
            locked.Position = 0;
            progress?.Report(1);
            return new Verified(update, final, actual, locked);
        }
        catch
        {
            await locked.DisposeAsync().ConfigureAwait(false);
            TryDelete(final);
            throw;
        }
    }

    public void LaunchInstaller(VerifiedUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (update is not Verified v || v.Disposed) throw new InvalidOperationException("Only a verified, still-open download can be run.");
        try
        {
            _start(v.InstallerPath, _options.InstallerArguments);
        }
        finally
        {
            v.Dispose(); // the installer runs now (its image can't change) or never started
        }
    }

    private static void StartElevated(string path, string arguments)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(path, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path)! });
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) // ERROR_CANCELLED: the UAC prompt was declined
        {
            throw new OperationCanceledException("The update was cancelled at the administrator prompt.", e);
        }
    }

    private async Task DownloadFileAsync(UpdateInfo update, string path, IProgress<double>? progress, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Https(update.InstallerUrl));
        req.Headers.Accept.ParseAdd("application/octet-stream");
        req.Headers.UserAgent.Add(Agent);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"The installer download answered {(int)resp.StatusCode}.");
        var total = resp.Content.Headers.ContentLength ?? (update.InstallerBytes > 0 ? update.InstallerBytes : (long?)null);
        if (total > _options.MaxInstallerBytes) throw new UpdateVerificationException("The installer is larger than any Clean My Windows installer should be.");

        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
        var buffer = new byte[1 << 16];
        long done = 0;
        int n;
        while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            done += n;
            if (done > _options.MaxInstallerBytes) throw new UpdateVerificationException("The installer is larger than any Clean My Windows installer should be.");
            await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            if (total is > 0) progress?.Report(Math.Min(0.99, done / (double)total.Value));
        }
        if (update.InstallerBytes > 0 && done != update.InstallerBytes)
            throw new UpdateVerificationException("The installer download was incomplete.");
    }

    private async Task<byte[]> GetCappedAsync(Uri url, long cap, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Https(url));
        req.Headers.Accept.ParseAdd("application/octet-stream");
        req.Headers.UserAgent.Add(Agent);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new UpdateVerificationException($"A release file couldn't be downloaded ({(int)resp.StatusCode}).");
        return await ReadCappedAsync(resp, cap, ct).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadCappedAsync(HttpResponseMessage resp, long cap, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength > cap) throw new InvalidDataException("Response too large.");
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        int n;
        while ((n = await s.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > cap) throw new InvalidDataException("Response too large.");
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    /// <summary>Release files are fetched over https only (the signature would catch a swap; this keeps it private too).</summary>
    private static Uri Https(Uri url) =>
        url.IsAbsoluteUri && url.Scheme == Uri.UriSchemeHttps ? url : throw new UpdateVerificationException("Release files must be downloaded over https.");

    private static UpdateCheckResult Unavailable(string message) => new(UpdateCheckStatus.FeedUnavailable, null, message);

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static (Uri Url, long Size)? Asset(JsonElement release, string name)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var a in assets.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object || Str(a, "name") != name) continue;
            var url = UpdateOptions.Https(Str(a, "browser_download_url"));
            if (url is null) return null;
            var size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var bytes) ? bytes : 0;
            return (url, size);
        }
        return null;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private sealed class Verified(UpdateInfo update, string path, string sha256, FileStream lockHandle) : VerifiedUpdate
    {
        public override UpdateInfo Update => update;
        public override string InstallerPath => path;
        public override string Sha256 => sha256;
        public bool Disposed { get; private set; }
        public override void Dispose()
        {
            if (Disposed) return;
            Disposed = true;
            lockHandle.Dispose();
        }
    }
}
