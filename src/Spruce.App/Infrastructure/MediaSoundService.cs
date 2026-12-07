using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Spruce.App.Infrastructure;

/// <summary>
/// Plays assets\sounds\*.wav through a small pool of MediaPlayer instances (DESIGN.md §6, assets/README.md).
/// Holiday files already contain the plain sound plus the holiday layer, so in holiday mode they play instead of
/// the plain file. Ticks are limited to 8 per second and get a random rate (pitch) between 0.88 and 1.15.
/// Players are kept off the system media controls (no "now playing" card).
/// </summary>
public sealed class MediaSoundService : ISoundService, IDisposable
{
    private const int TickVoices = 3;
    private readonly string _dir;
    private readonly Dictionary<string, MediaPlayer[]> _players = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _next = new(StringComparer.Ordinal);
    private readonly Random _random = new();
    private readonly Lock _gate = new();
    private long _lastTick;
    private bool _disposed;

    public MediaSoundService(string soundsDirectory) => _dir = soundsDirectory;

    public bool IsEnabled { get; set; } = true;
    public bool HolidayLayer { get; set; }

    /// <summary>Extra mute checked on every play. App wires it to Windows' notification state (WindowsQuiet:
    /// first-run quiet time, presentation mode, full-screen apps and games; not Focus), cached for 5 seconds.</summary>
    public Func<bool>? IsQuiet { get; set; }

    public void Play(SoundEvent sound)
    {
        if (!IsEnabled || _disposed || (IsQuiet?.Invoke() ?? false)) return;
        if (sound == SoundEvent.Tick)
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastTick) < 125) return;
            Interlocked.Exchange(ref _lastTick, now);
        }
        var name = FileFor(sound, HolidayLayer);
        if (name is null) return;
        try
        {
            var player = Rent(name, sound == SoundEvent.Tick ? TickVoices : 2);
            if (player is null) return;
            var session = player.PlaybackSession;
            session.PlaybackRate = sound == SoundEvent.Tick ? 0.88 + _random.NextDouble() * 0.27 : 1.0;
            session.Position = TimeSpan.Zero;
            player.Play();
        }
        catch (Exception)
        {
            // Sound is decoration: a missing device or file never breaks the app.
        }
    }

    /// <summary>Switch on/off sounds (the shared Toggle event plays the "on" sound).</summary>
    public void PlayToggle(bool on)
    {
        if (!IsEnabled || _disposed || (IsQuiet?.Invoke() ?? false)) return;
        try { Rent(on ? "toggle-on" : "toggle-off", 2)?.Play(); }
        catch (Exception) { }
    }

    public static string? FileFor(SoundEvent sound, bool holiday)
    {
        var baseName = sound switch
        {
            SoundEvent.Tock => "tock",
            SoundEvent.Scan => "scan",
            SoundEvent.Tick => "tick",
            SoundEvent.Found => "found",
            SoundEvent.Sweep => "sweep",
            SoundEvent.Done => "done",
            SoundEvent.Error => "error",
            SoundEvent.Poof => "poof",
            SoundEvent.Toggle => "toggle-on",
            SoundEvent.Open => "open",
            SoundEvent.Close => "close",
            SoundEvent.Select => "select",
            _ => null,
        };
        if (baseName is null) return null;
        // Only these four have holiday versions (assets/README.md).
        return holiday && baseName is "scan" or "found" or "sweep" or "done" ? baseName + "-holiday" : baseName;
    }

    private MediaPlayer? Rent(string name, int voices)
    {
        lock (_gate)
        {
            if (!_players.TryGetValue(name, out var pool))
            {
                var path = Path.Combine(_dir, name + ".wav");
                if (!File.Exists(path)) return null;
                pool = new MediaPlayer[voices];
                for (int i = 0; i < voices; i++)
                {
                    var p = new MediaPlayer
                    {
                        AutoPlay = false,
                        IsLoopingEnabled = false,
                        AudioCategory = MediaPlayerAudioCategory.SoundEffects,
                        Source = MediaSource.CreateFromUri(new Uri(path)),
                    };
                    p.CommandManager.IsEnabled = false;
                    pool[i] = p;
                }
                _players[name] = pool;
                _next[name] = 0;
            }
            var idx = _next[name];
            _next[name] = (idx + 1) % pool.Length;
            return pool[idx];
        }
    }

    /// <summary>Creates the players for the common sounds up front so the first Scan has no delay.</summary>
    public void Preload()
    {
        foreach (var n in new[] { "tock", "scan", "tick", "found", "sweep", "done", "open", "close", "select", "toggle-on", "toggle-off" })
            Rent(n, n == "tick" ? TickVoices : 2);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var pool in _players.Values)
                foreach (var p in pool) p.Dispose();
            _players.Clear();
        }
    }
}
