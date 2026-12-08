using System.Text.Json;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>Append-only journal of every connection and request: one JSON object per line in
/// %ProgramData%\Clean My Windows\helper\audit.log (rolled to audit.1.log at 10 MB). Only SYSTEM and Administrators can read or write it.</summary>
internal sealed class FileAuditLog : IHelperAuditLog, IDisposable
{
    private const long MaxBytes = 10 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _path;
    private readonly ILogger _log;
    private readonly Lock _lock = new();
    private StreamWriter? _writer;

    public FileAuditLog(string directory, ILogger<FileAuditLog> log)
    {
        _path = Path.Combine(directory, "audit.log");
        _log = log;
    }

    public void Record(AuditEntry entry)
    {
        var line = JsonSerializer.Serialize(new
        {
            t = entry.TimeUtc,
            pid = entry.Client.ProcessId,
            user = entry.Client.UserName,
            sid = entry.Client.UserSid,
            exe = entry.Client.ImagePath,
            id = entry.RequestId,
            op = entry.Op,
            phase = entry.Phase,
            detail = entry.Detail is { Length: > 4096 } d ? d[..4096] + "…" : entry.Detail,
        }, Json);

        lock (_lock)
        {
            try
            {
                _writer ??= Open();
                if (_writer.BaseStream.Length > MaxBytes)
                {
                    _writer.Dispose();
                    File.Move(_path, Path.Combine(Path.GetDirectoryName(_path)!, "audit.1.log"), overwrite: true);
                    _writer = Open();
                }
                _writer.WriteLine(line);
                _writer.Flush();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.LogError(e, "Could not write the helper journal");
                _writer?.Dispose();
                _writer = null;
            }
        }
        if (entry.Phase is "rejected" or "end" && entry.Detail?.StartsWith("fault:", StringComparison.Ordinal) == true)
            _log.LogError("Request {Op} #{Id} faulted: {Detail}", entry.Op, entry.RequestId, entry.Detail);
    }

    private StreamWriter Open() =>
        new(new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read)) { AutoFlush = false };

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}
