using System.Collections.Concurrent;
using System.Text;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>
/// The helper's own log: %ProgramData%\Clean My Windows\logs\helper.log at Information and above (beside the Event
/// Log), rolled at 5 MB with five backups (<see cref="RollingFiles"/>). Each line carries the client's trace id when
/// it was written while a request ran (<see cref="IpcTrace.Current"/>). Nothing is written until <see cref="Enable"/>:
/// the folder is secured first (Program.cs); lines logged before that wait in a short buffer.
/// </summary>
internal sealed class FileLoggerProvider : ILoggerProvider
{
    private const long MaxBytes = 5 * 1024 * 1024;
    private const int MaxPending = 500;

    private readonly Lock _lock = new();
    private readonly Queue<string> _pending = new();
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new(StringComparer.Ordinal);
    private string? _path;
    private StreamWriter? _writer;
    private bool _disposed;

    public static FileLoggerProvider Instance { get; } = new();

    /// <summary>The current log file (null until enabled).</summary>
    public string? FilePath => _path;

    /// <summary>Starts writing to <paramref name="directory"/>\helper.log (already secured) and flushes the buffer.</summary>
    public void Enable(string directory)
    {
        lock (_lock)
        {
            if (_disposed || _path is not null) return;
            _path = Path.Combine(directory, "helper.log");
            while (_pending.Count > 0) WriteLocked(_pending.Dequeue());
        }
    }

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, c => new FileLogger(this, c));

    internal void Write(string line)
    {
        lock (_lock)
        {
            if (_disposed) return;
            if (_path is null)
            {
                if (_pending.Count >= MaxPending) _pending.Dequeue();
                _pending.Enqueue(line);
                return;
            }
            WriteLocked(line);
        }
    }

    private void WriteLocked(string line)
    {
        try
        {
            _writer ??= Open();
            if (_writer.BaseStream.Length > MaxBytes)
            {
                _writer.Dispose();
                _writer = null;
                RollingFiles.Roll(_path!);
                _writer = Open();
            }
            _writer.Write(line);
            _writer.Flush();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The Event Log still has the line; try the file again on the next one.
            _writer?.Dispose();
            _writer = null;
        }
    }

    private StreamWriter Open() =>
        new(new FileStream(_path!, FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete), new UTF8Encoding(false));

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }

    private sealed class FileLogger(FileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var sb = new StringBuilder(256);
            sb.Append(DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture));
            sb.Append(' ').Append(Level(logLevel)).Append(' ').Append(category).Append(": ").Append(formatter(state, exception));
            if (IpcTrace.Current is { } trace) sb.Append(" [trace ").Append(trace).Append(']');
            if (exception is not null) sb.AppendLine().Append(exception);
            sb.AppendLine();
            owner.Write(sb.ToString());
        }

        private static string Level(LogLevel l) => l switch
        {
            LogLevel.Information => "INFO ",
            LogLevel.Warning => "WARN ",
            LogLevel.Error => "ERROR",
            LogLevel.Critical => "CRIT ",
            _ => l.ToString().ToUpperInvariant(),
        };
    }
}
