using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace GroovePaper;

internal sealed class NetEaseSource
{
    private static readonly string ClientFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetEase", "CloudMusic");
    private static readonly string QueuePath = Path.Combine(ClientFolder, "webdata", "file", "playingList");

    private static readonly HttpClient ArtworkClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = TimeSpan.FromSeconds(4),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    };

    private readonly Dictionary<string, NetEaseSong> _songs = new(StringComparer.OrdinalIgnoreCase);
    private readonly NetEasePlaybackLog _playback = new(Path.Combine(ClientFolder, "cloudmusic.elog"));
    private long _queueStamp = -1;
    private NetEaseSong?[] _queue = [];
    private nint _window;
    private int _playerId;
    private string _artKey = "";
    private Task<BitmapSource?>? _artTask;
    private long _coverRequestedAt;

    public Track? Read()
    {
        string title = "";
        _window = 0;
        _playerId = 0;
        var playerId = 0;
        var identities = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("cloudmusic"))
        {
            using (process)
            {
                try
                {
                    if (process.HasExited) continue;
                    identities.Add(process.Id);
                    var caption = process.MainWindowTitle.Trim();
                    if (!caption.Contains(" - ", StringComparison.Ordinal)) continue;
                    title = caption;
                    _window = process.MainWindowHandle;
                    playerId = process.Id;
                }
                catch (InvalidOperationException)
                {
                }
            }
        }

        if (_window == 0)
        {
            _window = FindHost(identities, out playerId);
            if (_window == 0) return null;
            var caption = new StringBuilder(512);
            GetWindowText(_window, caption, caption.Capacity);
            title = caption.ToString().Trim();
        }
        _playerId = playerId;
        UpdateQueue();
        var split = title.LastIndexOf(" - ", StringComparison.Ordinal);
        var song = _songs.GetValueOrDefault(title);
        if (song is null && split >= 0)
            song = new NetEaseSong("", title[..split].Trim(), title[(split + 3)..].Trim(), TimeSpan.Zero, "");
        long earliestAnchor = 0;
        if (song is null)
        {
            // A hidden window can keep just the application name. Exclude events from a recycled PID.
            try
            {
                using var host = Process.GetProcessById(playerId);
                earliestAnchor = Environment.TickCount64 - (long)(DateTime.UtcNow - host.StartTime.ToUniversalTime()).TotalMilliseconds;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return null;
            }
        }
        var playback = _playback.Read(playerId, song, earliestAnchor);
        if (song is null && playback is not null)
            song = playback.Metadata ?? _queue.FirstOrDefault(item => item?.Id == playback.SongId);
        if (song is null) return null;
        var audio = playback?.Playing ?? FindAudioState(identities);
        var cover = song.Cover.Length > 0 ? song.Cover : playback?.Metadata?.Cover ?? "";
        var albumId = song.AlbumId.Length > 0 ? song.AlbumId : playback?.Metadata?.AlbumId ?? "";
        var albumTitle = song.AlbumTitle.Length > 0 ? song.AlbumTitle : playback?.Metadata?.AlbumTitle ?? "";
        var retry = _artTask is { IsCompletedSuccessfully: true } && _artTask.Result is null
            && Stopwatch.GetElapsedTime(_coverRequestedAt) > TimeSpan.FromSeconds(24);
        if (_artKey != cover || (cover.Length > 0 && retry))
        {
            _artKey = cover;
            _coverRequestedAt = Stopwatch.GetTimestamp();
            _artTask = LoadCoverAsync(cover);
        }
        var art = _artTask is { IsCompletedSuccessfully: true } ? _artTask.Result : null;
        return new Track(song.Title, song.Artist, art, audio == true, audio == false,
            TimeSpan.FromMilliseconds(playback?.PositionMs ?? 0),
            playback is { DurationMs: > 0 } ? TimeSpan.FromMilliseconds(playback.DurationMs) : song.Duration,
            1, playback?.HasPosition == true, Stopwatch.GetTimestamp(), playback?.SongId ?? song.Id, albumId, albumTitle)
            { SourceId = MediaPlatform.NetEaseId };
    }

    private static nint FindHost(HashSet<int> processIds, out int playerId)
    {
        nint host = 0;
        while ((host = FindWindowEx(0, host, "OrpheusBrowserHost", null)) != 0)
        {
            GetWindowThreadProcessId(host, out playerId);
            if (processIds.Contains(playerId)) return host;
        }
        playerId = 0;
        return 0;
    }

    public bool Toggle() => SendShortcut(0x50);

    public bool Skip(bool next) => SendShortcut(next ? (ushort)0x27 : (ushort)0x25);

    public bool HasPlayerWindow => _window != 0 && _playerId != 0 &&
        GetWindowThreadProcessId(_window, out var owner) != 0 && owner == _playerId;

    internal NetEaseSong[] Upcoming(string currentId, bool wrap)
    {
        UpdateQueue();
        return SelectUpcoming(_queue, currentId, wrap);
    }

    internal static NetEaseSong[] SelectUpcoming(NetEaseSong?[] queue, string currentId, bool wrap)
    {
        if (currentId.Length == 0 || queue.Count(track => track?.Id == currentId) != 1) return [];
        var current = Array.FindIndex(queue, track => track?.Id == currentId);
        var future = queue.Skip(current + 1);
        if (wrap) future = future.Concat(queue.Take(current));
        return future.TakeWhile(track => track is { Id.Length: > 0 })
            .Take(5).Select(track => track!).ToArray();
    }

    private bool SendShortcut(ushort key)
    {
        if (!HasPlayerWindow) return false;
        const int probeId = 0x4750;
        const ushort control = 0x11;
        const ushort alt = 0x12;
        const int alreadyRegistered = 1409;
        if (IsDown(0x10) || IsDown(0x5B) || IsDown(0x5C)) return false;
        if (RegisterHotKey(0, probeId, 0x0003, key))
        {
            UnregisterHotKey(0, probeId);
            return false;
        }
        if (Marshal.GetLastWin32Error() != alreadyRegistered) return false;

        var inputs = new List<Input>();
        var holdControl = IsDown(control);
        var holdAlt = IsDown(alt);
        if (!holdControl) inputs.Add(Key(control, false));
        if (!holdAlt) inputs.Add(Key(alt, false));
        inputs.Add(Key(key, false));
        inputs.Add(Key(key, true));
        if (!holdAlt) inputs.Add(Key(alt, true));
        if (!holdControl) inputs.Add(Key(control, true));
        return SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Input>()) == inputs.Count;
    }

    private static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    private void UpdateQueue()
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(QueuePath).Ticks;
            if (stamp == _queueStamp || !File.Exists(QueuePath)) return;
            using var file = new FileStream(QueuePath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > 24 * 1024 * 1024) return;
            using var json = JsonDocument.Parse(file);
            if (!json.RootElement.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array)
                return;
            var parsed = new Dictionary<string, NetEaseSong>(StringComparer.OrdinalIgnoreCase);
            var queue = new List<NetEaseSong?>();
            foreach (var row in list.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object ||
                    !row.TryGetProperty("track", out var track) || track.ValueKind != JsonValueKind.Object)
                {
                    queue.Add(null);
                    continue;
                }
                var id = Identifier(track);
                var name = String(track, "name");
                if (name.Length == 0)
                {
                    queue.Add(null);
                    continue;
                }
                var artists = track.TryGetProperty("artists", out var credits) && credits.ValueKind == JsonValueKind.Array
                    ? credits.EnumerateArray().Select(credit => String(credit, "name")).Where(n => n.Length != 0).ToArray()
                    : [];
                var album = track.TryGetProperty("album", out var albumObject) ? albumObject : default;
                var cover = String(album, "picUrl");
                var duration = track.TryGetProperty("duration", out var length) && length.ValueKind == JsonValueKind.Number
                    && length.TryGetInt64(out var ms) && ms is > 0 and < 864000000
                    ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;
                var found = new NetEaseSong(id, name, string.Join(" / ", artists), duration,
                    cover, Identifier(album), String(album, "name"));
                queue.Add(found);
                foreach (var separator in new[] { " / ", "/", "、", ", " })
                    parsed.TryAdd(name + " - " + string.Join(separator, artists), found);
            }
            _songs.Clear();
            foreach (var (key, song) in parsed) _songs.Add(key, song);
            _queue = queue.ToArray();
            _queueStamp = stamp;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // An atomic replacement is picked up on the next media refresh.
        }
    }

    private static string String(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value)
        && value.ValueKind == JsonValueKind.String ? (value.GetString() ?? "").Trim() : "";

    private static string Identifier(JsonElement node) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty("id", out var id)
        && id.ValueKind == JsonValueKind.Number ? id.GetRawText() : String(node, "id");

    internal static string? AlbumCommand(string albumId) => PlaybackCommand("album", albumId);

    private static string? PlaybackCommand(string type, string id)
    {
        if (id.Length is 0 or > 18 || id.Any(character => !char.IsAsciiDigit(character))) return null;
        var command = JsonSerializer.SerializeToUtf8Bytes(new { cmd = "play", type, id });
        return "orpheus://" + Convert.ToBase64String(command);
    }

    public static bool PlayAlbum(string albumId) => LaunchPlayback(AlbumCommand(albumId));

    private static bool LaunchPlayback(string? uri)
    {
        if (uri is null) return false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static bool? FindAudioState(HashSet<int> identities)
    {
        var known = false;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    for (var index = 0; index < sessions.Count; index++)
                    {
                        using var session = sessions[index];
                        if (!identities.Contains((int)session.GetProcessID)) continue;
                        known = true;
                        if (session.State == AudioSessionState.AudioSessionStateActive) return true;
                    }
                }
            }
        }
        catch (COMException)
        {
        }
        return known ? false : null;
    }

    internal static async Task<BitmapSource?> LoadCoverAsync(string cover, CancellationToken token = default)
    {
        if (!Uri.TryCreate(cover, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") ||
            !uri.Host.EndsWith(".music.126.net", StringComparison.OrdinalIgnoreCase))
            return null;
        var https = new UriBuilder(uri) { Scheme = "https", Port = -1, Query = "param=512y512" }.Uri;
        try
        {
            var data = await ArtworkClient.GetByteArrayAsync(https, token).ConfigureAwait(false);
            using var stream = new MemoryStream(data, false);
            return MediaSource.DecodeArt(stream);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException
                                  or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static Input Key(ushort key, bool up) => new()
    {
        Type = 1,
        Data = new InputData { Keyboard = new KeyboardInput
            { VirtualKey = key, Flags = (up ? 2u : 0u) | (key is 0x25 or 0x27 ? 1u : 0u) } }
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nint ExtraInfo;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string className, string? caption);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int length);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

}
