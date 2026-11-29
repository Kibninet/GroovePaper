using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace GroovePaper;

internal sealed class ListeningHistory
{
    private readonly string _path;
    private Dictionary<string, long> _counts;
    private string _key = "";
    private long _lastSample;
    private long _lastWrite;
    private bool _lastPlaying;
    private bool _counted;
    private double _listened;
    private TimeSpan _lastPosition;

    public ListeningHistory(string path)
    {
        _path = path;
        _counts = Load(path);
    }

    public static string Key(Track? track)
    {
        if (track is null || string.IsNullOrWhiteSpace(track.Title)) return "";
        return track.SongId.Length > 0
            ? "netease:" + track.SongId
            : (track.Artist.Trim() + "\n" + track.Title.Trim()).ToUpperInvariant();
    }

    public long Count(Track? track) => _counts.GetValueOrDefault(Key(track));

    public bool Observe(Track? track, TimeSpan position, bool counting)
    {
        var key = Key(track);
        if (key.Length == 0 || track is null)
        {
            _key = "";
            _lastSample = 0;
            _lastPlaying = false;
            return false;
        }
        var now = Stopwatch.GetTimestamp();
        var repeat = _key == key && track.HasPosition && track.Duration.TotalSeconds > 8
            && _lastPosition >= track.Duration - TimeSpan.FromSeconds(2) && position.TotalSeconds < 2
            && _lastPlaying && counting;
        if (_key != key || repeat)
        {
            _key = key;
            _listened = 0;
            _counted = false;
            _lastSample = 0;
        }

        if (_lastSample != 0 && _lastPlaying && counting)
        {
            var seconds = Stopwatch.GetElapsedTime(_lastSample, now).TotalSeconds;
            var advanced = (position - _lastPosition).TotalSeconds;
            if (seconds <= 1 && (!track.HasPosition || (advanced >= -.2 &&
                advanced <= 1 + seconds * track.Rate && (track.Duration <= TimeSpan.Zero || position < track.Duration))))
                _listened += seconds;
        }
        _lastPlaying = counting;
        _lastSample = now;
        _lastPosition = position;

        var threshold = track.Duration.TotalSeconds > 0 ? Math.Min(30, track.Duration.TotalSeconds / 2) : 30;
        if (_counted || _listened < threshold ||
            (_lastWrite != 0 && Stopwatch.GetElapsedTime(_lastWrite, now).TotalSeconds < 1)) return false;
        _lastWrite = now;
        return _counted = SaveOne(key);
    }

    private bool SaveOne(string key)
    {
        // The older widget can remain open during an upgrade. Serialize local count writes.
        using var writer = new Mutex(false, "Local\\GroovePaper.ListeningHistory");
        var owns = false;
        try
        {
            try { owns = writer.WaitOne(0); }
            catch (AbandonedMutexException) { owns = true; }
            if (!owns) return false;
            var updated = Load(_path);
            updated[key] = updated.GetValueOrDefault(key) + 1;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + "." + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(updated));
                File.Move(temp, _path, true);
                _counts = updated;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            if (owns) writer.ReleaseMutex();
        }
    }

    private static Dictionary<string, long> Load(string path)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(path)) ?? []; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}
