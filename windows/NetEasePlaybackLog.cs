using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GroovePaper;

internal sealed class NetEasePlaybackLog
{
    private const int MaximumRead = 16 * 1024 * 1024;
    private static readonly byte[] Decode = Enumerable.Range(0, 256).Select(value =>
    {
        var high = value >> 4;
        return (byte)(((high ^ ((value + 8) & 15)) << 4) | ((value >> 6) << 2) | ((~high) & 3));
    }).ToArray();

    private const string JsonString = @"""(?:[^""\\]|\\.)*""";
    private static readonly Regex Header = new(@"^\[(\d+):\d+:\d{4}/\d{6}:(\d+):[^\]]+\](?:\s+\[([^\]]+)\])?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Event = new(@"""(playOneTrackInPlayingList|checkPlayPrivilege|nativePlay|refreshCurPlaying|native播放资源load完成，开始播放|native播放state|setPlayingPosition|onPlayEnd handle reason)""\s*,",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex StateFields = new(@"^\s*([12])\s*,\s*""(\d+)(?:_[^""]*)?""",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Number = new(@"^\s*(-?\d+(?:\.\d+)?)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex TrackObject = new(@"""track""\s*:\s*\{", RegexOptions.Compiled);
    private static readonly Regex AlbumObject = new(@"""album""\s*:\s*\{([^}]*)", RegexOptions.Compiled);
    private static readonly Regex Name = Field("name");
    private static readonly Regex Id = Field("id");
    private static readonly Regex SongId = Field("songId");
    private static readonly Regex Cover = Field("picUrl");
    private static readonly Regex Reason = Field("reason");
    private static readonly Regex TrackDuration = Field("duration");
    private static readonly Regex SongDuration = Field("songDuration");
    private static readonly Regex Artists = new(@"""artists""\s*:\s*\[([^\]]*)", RegexOptions.Compiled);

    private readonly string _path;
    private long _offset;
    private DateTime _created;
    private int _pid;
    private string _songId = "";
    private NetEaseSong? _current;
    private NetEaseSong? _candidate;
    private long _anchor;
    private double _position;
    private double _duration;
    private bool? _playing;
    private bool _hasPosition;

    public NetEasePlaybackLog(string path) => _path = path;

    public Snapshot? Read(int processId, NetEaseSong? song, long earliestAnchor = 0)
    {
        try
        {
            var created = File.GetCreationTimeUtc(_path);
            using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var end = file.Length;
            if (_pid != processId || _created != created || _offset > end)
            {
                _created = created;
                _pid = processId;
                _offset = 0;
                _songId = "";
                _current = _candidate = null;
                _anchor = 0;
                _position = _duration = 0;
                _hasPosition = false;
                _playing = null;
            }

            if (_offset < end)
            {
                var start = Math.Max(_offset, end - MaximumRead);
                var count = (int)(end - start);
                var buffer = new byte[count];
                file.Position = start;
                var read = file.ReadAtLeast(buffer, buffer.Length, false);
                for (var index = 0; index < read; index++) buffer[index] = Decode[buffer[index]];
                var lineStart = 0;
                if (start > _offset)
                {
                    var firstNewline = Array.IndexOf(buffer, (byte)'\n', 0, read);
                    lineStart = firstNewline < 0 ? read : firstNewline + 1;
                }
                for (var index = lineStart; index < read; index++)
                {
                    if (buffer[index] != '\n') continue;
                    Apply(Encoding.UTF8.GetString(buffer, lineStart, index - lineStart));
                    lineStart = index + 1;
                }
                _offset = start + lineStart;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (_songId.Length == 0) return null;
        var sameSong = song is null ? _anchor > 0 && _anchor >= earliestAnchor
            : song.Id.Length > 0 ? song.Id == _songId
            : _current is { } known && TrackSignature.SameName(song.Title, known.Title) &&
              (known.Artist.Length == 0 || TrackSignature.SameArtist(song.Artist, known.Artist));
        if (!sameSong) return null;
        var duration = _duration > 0 ? _duration : song?.Duration.TotalMilliseconds ?? 0;
        return new Snapshot(_songId, _current, PositionAt(Environment.TickCount64), duration, _playing, _hasPosition);
    }

    private void Apply(string line)
    {
        var header = Header.Match(line);
        if (!header.Success || !int.TryParse(header.Groups[1].ValueSpan, out var pid) || pid != _pid ||
            !long.TryParse(header.Groups[2].ValueSpan, out var moment)) return;
        var entry = Event.Match(line, header.Length);
        if (!entry.Success || entry.Index - header.Length > 160) return;
        if (DateTime.TryParseExact(header.Groups[3].ValueSpan, "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var wall))
        {
            var now = Environment.TickCount64;
            var age = (DateTimeOffset.Now - new DateTimeOffset(wall)).TotalMilliseconds;
            if (Math.Abs((now - moment) - age) > 5000) moment = now - Math.Max(0, (long)age);
        }
        var value = line[(entry.Index + entry.Length)..];

        switch (entry.Groups[1].Value)
        {
            case "playOneTrackInPlayingList":
            case "checkPlayPrivilege":
            case "nativePlay":
            case "refreshCurPlaying":
                if (ReadSong(value) is { } metadata)
                {
                    _candidate = metadata;
                    if (metadata.Id == _songId) _current = metadata;
                }
                break;
            case "native播放资源load完成，开始播放":
                var started = Text(SongId, value);
                if (started.Length == 0) break;
                SelectSong(started);
                _duration = Milliseconds(SongDuration, value);
                if (_duration <= 0) _duration = _current?.Duration.TotalMilliseconds ?? 0;
                _position = 0;
                _anchor = moment;
                _hasPosition = true;
                _playing = true;
                break;
            case "native播放state":
                var state = StateFields.Match(value);
                if (!state.Success) break;
                SelectSong(state.Groups[2].Value);
                _position = PositionAt(moment);
                _anchor = moment;
                _playing = state.Groups[1].Value == "1";
                break;
            case "setPlayingPosition":
                var seek = Number.Match(value);
                if (_songId.Length == 0 || !seek.Success ||
                    !double.TryParse(seek.Groups[1].ValueSpan, NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var seconds) || seconds is < 0 or > 864_000) break;
                _position = seconds * 1000;
                _anchor = moment;
                _hasPosition = true;
                break;
            case "onPlayEnd handle reason":
                if (Text(Reason, value) != "end") break;
                _position = _duration > 0 ? _duration : PositionAt(moment);
                _anchor = moment;
                _playing = false;
                break;
        }
    }

    private void SelectSong(string id)
    {
        if (_songId == id) return;
        _songId = id;
        _current = _candidate?.Id == id ? _candidate : null;
        _duration = _current?.Duration.TotalMilliseconds ?? 0;
        _position = _anchor = 0;
        _hasPosition = false;
        _playing = null;
    }

    private double PositionAt(long moment)
    {
        var position = _position + (_hasPosition && _playing == true ? Math.Max(0, moment - _anchor) : 0);
        return _duration > 0 ? Math.Min(position, _duration) : position;
    }

    private static NetEaseSong? ReadSong(string value)
    {
        var track = TrackObject.Match(value);
        if (!track.Success) return null;
        var body = value[(track.Index + track.Length)..];
        var id = Text(Id, body);
        var title = Text(Name, body);
        if (id.Length == 0 || title.Length == 0) return null;
        var artists = Artists.Match(body);
        var artist = artists.Success
            ? string.Join(" / ", Name.Matches(artists.Groups[1].Value).Select(DecodeText))
            : "";
        var album = AlbumObject.Match(body);
        var albumBody = album.Success ? album.Groups[1].Value : "";
        return new NetEaseSong(id, title, artist, TimeSpan.FromMilliseconds(Milliseconds(TrackDuration, body)),
            Text(Cover, body), Text(Id, albumBody), Text(Name, albumBody));
    }

    private static Regex Field(string key) => new(
        "\"" + key + "\"\\s*:\\s*(" + JsonString + "|\\d+(?:\\.\\d+)?)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static string DecodeText(Match match)
    {
        if (!match.Success) return "";
        var text = match.Groups[1].Value;
        if (!text.StartsWith('"')) return text;
        try { return JsonSerializer.Deserialize<string>(text) ?? ""; }
        catch (JsonException) { return ""; }
    }

    private static string Text(Regex pattern, string source) => DecodeText(pattern.Match(source));

    private static double Milliseconds(Regex pattern, string source) =>
        double.TryParse(Text(pattern, source), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
        && value is > 0 and <= 864_000_000 ? value : 0;

    internal sealed record Snapshot(string SongId, NetEaseSong? Metadata, double PositionMs, double DurationMs,
                                    bool? Playing, bool HasPosition);
}

internal sealed record NetEaseSong(string Id, string Title, string Artist, TimeSpan Duration, string Cover,
                                  string AlbumId = "", string AlbumTitle = "");
