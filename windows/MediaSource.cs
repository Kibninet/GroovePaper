using System.IO;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Playback = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace GroovePaper;

internal sealed record Track(string Title, string Artist, BitmapSource? Art, bool Playing, bool Paused,
                             TimeSpan Position, TimeSpan Duration, double Rate,
                             bool HasPosition, long SampledAt, string SongId = "", string AlbumId = "", string AlbumTitle = "")
{
    public string SourceId { get; init; } = "";
    internal Session? PlaybackSession { get; init; }

    public TimeSpan CurrentPosition()
    {
        var position = Position;
        if (Playing && HasPosition)
            position += System.Diagnostics.Stopwatch.GetElapsedTime(SampledAt) * Rate;
        return Duration > TimeSpan.Zero && position > Duration ? Duration : position;
    }
}

internal enum QueueAction { Preview, PlayQueuedTrack, Next, Previous }
internal enum QueuePlayResult { Played, Unavailable, OrderChanged, TimedOut }
internal sealed record UpcomingTrack(string Title, string Artist, string SongId, string Cover, QueueAction Action, int Seconds = 0);

internal sealed class MediaSource : IDisposable
{
    private Manager? _manager;
    private readonly NetEaseSource _netease = new();
    private readonly QqMusicQueue _qqQueue = new();
    private bool _usingNetEase;
    private string? _sessionDuringNetEase;
    private Session? _session;
    private volatile bool _metadataChanged = true;
    private bool _disposed;
    private (string Title, string Artist, string Album, BitmapSource? Art) _metadata = ("", "", "", null);
    private Task<BitmapSource?>? _sessionArtwork;
    private long _metadataReadAt;
    private DateTimeOffset? _timelineStamp;
    private DateTimeOffset? _previousTrackStamp;

    public event Action? Changed;
    public string PreferredSource { get; set; } = "";
    public IReadOnlyList<MediaChoice> Sources { get; private set; } = [];

    public async Task<Track?> ReadAsync()
    {
        if (_disposed) return null;
        if (_manager is null)
        {
            var manager = await Manager.RequestAsync();
            if (_disposed) return null;
            _manager = manager;
            _manager.CurrentSessionChanged += OnCurrentSession;
            _manager.SessionsChanged += OnSessions;
        }

        var current = _manager.GetCurrentSession();
        var sessions = _manager.GetSessions();
        var preference = PreferredSource;
        var selected = preference.Length == 0
            ? IsPlaying(current) ? current : sessions.FirstOrDefault(IsPlaying) ?? current ?? sessions.FirstOrDefault()
            : sessions.Where(candidate => MediaPlatform.Id(candidate.SourceAppUserModelId) == preference)
                .OrderByDescending(IsPlaying).FirstOrDefault();
        var selectedId = selected is null ? "" : MediaPlatform.Id(selected.SourceAppUserModelId);
        var netease = selectedId == MediaPlatform.NetEaseId;
        var neteaseTrack = _netease.Read();
        var choices = sessions.Select(candidate => MediaPlatform.Id(candidate.SourceAppUserModelId));
        if (neteaseTrack is not null) choices = choices.Append(MediaPlatform.NetEaseId);
        Sources = choices.Where(id => id.Length > 0).Distinct().Select(id => new MediaChoice(id, MediaPlatform.Name(id)))
            .OrderBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (neteaseTrack is { } fallback && ShouldUseNetEase(preference, selectedId, IsPlaying(selected),
            fallback.Playing, _usingNetEase && selected?.SourceAppUserModelId == _sessionDuringNetEase))
        {
            if (!_usingNetEase || fallback.Playing) _sessionDuringNetEase = selected?.SourceAppUserModelId;
            _usingNetEase = true;
            Bind(null);
            return fallback;
        }
        _usingNetEase = false;
        if (!Equals(_session, selected))
            Bind(selected);

        var session = _session;
        if (session is null) return null;
        if (_sessionArtwork is { IsCompletedSuccessfully: true, Result: { } availableArt })
            _metadata.Art = availableArt;
        var changedTrack = false;
        var metadataAge = System.Diagnostics.Stopwatch.GetElapsedTime(_metadataReadAt).TotalSeconds;
        var metadataEvent = _metadataChanged;
        if (metadataEvent || metadataAge >= (_metadata.Title.Length == 0 ? 1 : _metadata.Art is null ? 3 : 5))
        {
            _metadataChanged = false;
            _metadataReadAt = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                var properties = await session.TryGetMediaPropertiesAsync();
                var reportedTitle = properties.Title?.Trim() ?? "";
                var reportedArtist = (string.IsNullOrWhiteSpace(properties.Artist)
                    ? properties.AlbumArtist : properties.Artist)?.Trim() ?? "";
                var reportedAlbum = properties.AlbumTitle?.Trim() ?? "";
                changedTrack = _metadata.Title.Length > 0 &&
                    (_metadata.Title != reportedTitle || _metadata.Artist != reportedArtist ||
                     (_metadata.Album.Length > 0 && reportedAlbum.Length > 0 && _metadata.Album != reportedAlbum));
                if (changedTrack || _metadata.Art is null && _sessionArtwork?.IsCompleted != false || metadataEvent)
                    _sessionArtwork = LoadArtAsync(properties);
                var loadedArt = _sessionArtwork is { IsCompletedSuccessfully: true } ? _sessionArtwork.Result : null;
                _metadata = (reportedTitle, reportedArtist,
                    !changedTrack && reportedAlbum.Length == 0 ? _metadata.Album : reportedAlbum,
                    loadedArt ?? (changedTrack ? null : _metadata.Art));
            }
            catch
            {
                _metadataChanged = true;
                throw;
            }
        }

        if (_disposed) return null;
        var info = session.GetPlaybackInfo();
        var timeline = session.GetTimelineProperties();
        var playing = info?.PlaybackStatus == Playback.Playing;
        var rate = info?.PlaybackRate ?? 1;
        if (rate is <= 0 or > 8) rate = 1;
        var position = timeline.Position - timeline.StartTime;
        var duration = timeline.EndTime - timeline.StartTime;
        if (duration <= TimeSpan.Zero && info?.PlaybackType == Windows.Media.MediaPlaybackType.Music &&
            timeline.MinSeekTime <= timeline.StartTime && timeline.MaxSeekTime > timeline.StartTime)
            duration = timeline.MaxSeekTime - timeline.StartTime;
        var age = DateTimeOffset.UtcNow - timeline.LastUpdatedTime;
        if (changedTrack) _previousTrackStamp = _timelineStamp == timeline.LastUpdatedTime ? _timelineStamp : null;
        if (_previousTrackStamp != timeline.LastUpdatedTime) _previousTrackStamp = null;
        _timelineStamp = timeline.LastUpdatedTime;
        var hasPosition = _previousTrackStamp is null && (position > TimeSpan.Zero || duration > TimeSpan.Zero);
        if (!hasPosition)
        {
            position = TimeSpan.Zero;
            duration = TimeSpan.Zero;
        }
        if (hasPosition && playing && age > TimeSpan.Zero && age < TimeSpan.FromHours(24))
        {
            var estimated = position + age * rate;
            if (duration > TimeSpan.Zero)
                position = estimated > duration ? duration : estimated;
            else if (age < TimeSpan.FromMinutes(1))
                position = estimated;
        }

        var (title, artist, albumTitle, art) = _metadata;
        var paused = info?.PlaybackStatus == Playback.Paused;
        var songId = "";
        var albumId = "";
        if (netease && neteaseTrack is { } match &&
            (title.Length == 0 || TrackSignature.SameName(title, match.Title)) &&
            (artist.Length == 0 || match.Artist.Length == 0 || TrackSignature.SameArtist(artist, match.Artist)) &&
            (albumTitle.Length == 0 || match.AlbumTitle.Length == 0 || TrackSignature.SameName(albumTitle, match.AlbumTitle)))
        {
            if (title.Length == 0) title = match.Title;
            if (artist.Length == 0) artist = match.Artist;
            art ??= match.Art;
            songId = match.SongId;
            albumId = match.AlbumId;
            if (match.AlbumTitle.Length > 0) albumTitle = match.AlbumTitle;
            if (duration <= TimeSpan.Zero) duration = match.Duration;
            if (match.HasPosition)
            {
                position = match.CurrentPosition();
                hasPosition = true;
                playing = match.Playing;
                paused = match.Paused;
                rate = match.Rate;
            }
        }

        return new Track(title, artist, art, playing,
            paused,
            position < TimeSpan.Zero ? TimeSpan.Zero : position,
            duration < TimeSpan.Zero ? TimeSpan.Zero : duration,
            rate, hasPosition, System.Diagnostics.Stopwatch.GetTimestamp(), songId, albumId, albumTitle)
            { SourceId = selectedId, PlaybackSession = session };
    }

    internal static bool ShouldUseNetEase(string preference, string selectedId, bool systemPlaying,
        bool localPlaying, bool retainedLocal)
    {
        if (selectedId == MediaPlatform.NetEaseId) return false;
        if (preference.Length > 0) return preference == MediaPlatform.NetEaseId;
        return !systemPlaying && (selectedId.Length == 0 || localPlaying || retainedLocal);
    }

    private Session? SessionFor(Track? track) =>
        track?.PlaybackSession is { } session && Equals(session, _session) && SessionMatches(track.SourceId, session)
            ? session : null;

    private static bool SessionMatches(string source, Session session) =>
        MediaPlatform.Id(session.SourceAppUserModelId) == source;

    private bool UsesLocalNetEase(Track? track) =>
        _usingNetEase && track is { SourceId: MediaPlatform.NetEaseId, PlaybackSession: null };

    public async Task<bool> ToggleAsync(Track? track)
    {
        if (UsesLocalNetEase(track)) return _netease.Toggle();
        if (SessionFor(track) is not { } session || session.GetPlaybackInfo() is not { } info) return false;
        var controls = info.Controls;
        if (controls.IsPlayPauseToggleEnabled && await session.TryTogglePlayPauseAsync()) return true;
        return info.PlaybackStatus == Playback.Playing
            ? controls.IsPauseEnabled && await session.TryPauseAsync()
            : controls.IsPlayEnabled && await session.TryPlayAsync();
    }

    private bool CanUseNetEaseShortcut(Track? track) =>
        track is { SourceId: MediaPlatform.NetEaseId } &&
        (UsesLocalNetEase(track) || SessionFor(track) is not null) && _netease.HasPlayerWindow;

    private async Task<bool> RequestSkipAsync(Track? track, bool next)
    {
        if (SessionFor(track) is { } session)
        {
            var request = next ? session.TrySkipNextAsync() : session.TrySkipPreviousAsync();
            if (await request.AsTask().WaitAsync(TimeSpan.FromSeconds(2))) return true;
        }

        return CanUseNetEaseShortcut(track) && _netease.Skip(next);
    }

    public async Task<QueuePlayResult> SkipAsync(Track? track, bool next)
    {
        if (track is null) return QueuePlayResult.Unavailable;
        var session = SessionFor(track);
        var local = CanUseNetEaseShortcut(track) ? _netease.Read() : null;
        var before = local ?? (session is null ? null : await ReadSkipSampleAsync(session));
        if (before is null || !await RequestSkipAsync(track, next)) return QueuePlayResult.Unavailable;

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        do
        {
            await Task.Delay(120);
            if (_disposed || (session is null ? !UsesLocalNetEase(track) : SessionFor(track) is null))
                return QueuePlayResult.Unavailable;
            var after = local is not null ? _netease.Read() : await ReadSkipSampleAsync(session!);
            if (after is not null && ConfirmedSkip(before, after, next))
            {
                _metadataChanged = true;
                return QueuePlayResult.Played;
            }
        }
        while (System.Diagnostics.Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(2.5));
        return QueuePlayResult.TimedOut;
    }

    private static async Task<Track> ReadSkipSampleAsync(Session session)
    {
        var properties = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1));
        var timeline = session.GetTimelineProperties();
        var artist = string.IsNullOrWhiteSpace(properties.Artist) ? properties.AlbumArtist : properties.Artist;
        return new Track(properties.Title?.Trim() ?? "", artist?.Trim() ?? "", null, false, false,
            timeline.Position - timeline.StartTime, timeline.EndTime - timeline.StartTime, 1,
            timeline.EndTime > timeline.StartTime, System.Diagnostics.Stopwatch.GetTimestamp(),
            AlbumTitle: properties.AlbumTitle?.Trim() ?? "");
    }

    internal static bool ConfirmedSkip(Track before, Track after, bool next)
    {
        if (before.SongId.Length > 0 && after.SongId.Length > 0 && before.SongId != after.SongId) return true;
        if (after.Title.Length == 0 || before.Title.Length == 0) return false;
        if (!TrackSignature.SameName(before.Title, after.Title) ||
            HasDifferentValue(before.Artist, after.Artist) ||
            HasDifferentValue(before.AlbumTitle, after.AlbumTitle)) return true;
        // Some players restart the song when Previous is pressed after its first few seconds.
        return !next && before.HasPosition && after.HasPosition &&
            before.Position >= TimeSpan.FromSeconds(4) && after.Position <= TimeSpan.FromSeconds(2);
    }

    private static bool HasDifferentValue(string before, string after) =>
        before.Length > 0 && after.Length > 0 && !TrackSignature.SameName(before, after);

    public UpcomingTrack[] GetUpcoming(Track? current)
    {
        if (current is null) return [];
        var info = SessionFor(current)?.GetPlaybackInfo();
        var neteaseControl = CanUseNetEaseShortcut(current);
        if (MediaPlatform.IsQqMusic(current.SourceId) && info is not null && CanFollowOrder(info))
        {
            var queue = _qqQueue.Upcoming(current);
            if (queue.Length > 0)
                return queue.Select(row => new UpcomingTrack(row.Title, row.Artist, row.Key, "",
                    info.Controls.IsNextEnabled ? QueueAction.PlayQueuedTrack : QueueAction.Preview, row.Seconds)).ToArray();
        }
        if (current.SourceId == MediaPlatform.NetEaseId && (info is not null || neteaseControl) &&
            CanFollowOrder(info))
        {
            var queue = _netease.Upcoming(current.SongId, info?.AutoRepeatMode == Windows.Media.MediaPlaybackAutoRepeatMode.List);
            if (queue.Length > 0)
            {
                var action = neteaseControl || info?.Controls.IsNextEnabled == true
                    ? QueueAction.PlayQueuedTrack : QueueAction.Preview;
                return queue.Select(track => new UpcomingTrack(track.Title, track.Artist, track.Id, track.Cover, action)).ToArray();
            }
        }
        var controls = new List<UpcomingTrack>(2);
        if (neteaseControl || info?.Controls.IsNextEnabled == true)
            controls.Add(new UpcomingTrack("下一首", "", "", "", QueueAction.Next));
        if (neteaseControl || info?.Controls.IsPreviousEnabled == true)
            controls.Add(new UpcomingTrack("上一首", "", "", "", QueueAction.Previous));
        return controls.ToArray();
    }

    public async Task<QueuePlayResult> TryPlayQueuedTrackAsync(Track? track, string requestedId)
    {
        if (track is not null && MediaPlatform.IsQqMusic(track.SourceId))
            return await PlayQqQueuedTrackAsync(track, requestedId);
        if (track is not { SourceId: MediaPlatform.NetEaseId }) return QueuePlayResult.Unavailable;
        var info = SessionFor(track)?.GetPlaybackInfo();
        if ((!CanUseNetEaseShortcut(track) && info?.Controls.IsNextEnabled != true) || !CanFollowOrder(info))
            return QueuePlayResult.Unavailable;

        var wrap = info?.AutoRepeatMode == Windows.Media.MediaPlaybackAutoRepeatMode.List;
        var queue = _netease.Upcoming(track.SongId, wrap).Select(item => item.Id).ToArray();
        var target = Array.IndexOf(queue, requestedId);
        if (target < 0) return QueuePlayResult.OrderChanged;
        var result = await FollowQueueAsync(track.SongId, queue[..(target + 1)],
            id => _netease.Upcoming(id, wrap).FirstOrDefault()?.Id,
            () => Task.FromResult(_netease.Read()?.SongId),
            () => !_disposed && (UsesLocalNetEase(track) || SessionFor(track) is { } session && CanFollowOrder(session.GetPlaybackInfo())),
            () => RequestSkipAsync(track, true));
        if (result != QueuePlayResult.Played) return result;
        _metadataChanged = true;

        if (SessionFor(track) is { } selected && selected.GetPlaybackInfo() is { } last &&
            last.PlaybackStatus != Playback.Playing && last.Controls.IsPlayEnabled)
            await selected.TryPlayAsync();
        else if (UsesLocalNetEase(track) && _netease.Read() is { Paused: true, SongId: var song } && song == requestedId)
            _netease.Toggle();
        return QueuePlayResult.Played;
    }

    private static bool CanFollowOrder(GlobalSystemMediaTransportControlsSessionPlaybackInfo? info) =>
        info?.IsShuffleActive != true && info?.AutoRepeatMode != Windows.Media.MediaPlaybackAutoRepeatMode.Track;

    private async Task<QueuePlayResult> PlayQqQueuedTrackAsync(Track track, string requestedId)
    {
        if (SessionFor(track) is not { } session || session.GetPlaybackInfo() is not { } info ||
            !CanFollowOrder(info) || !info.Controls.IsNextEnabled) return QueuePlayResult.Unavailable;
        var rows = await _qqQueue.ReadForPlaybackAsync(track);
        var current = QqMusicQueue.FindTrack(rows, track.Title, track.Artist);
        if (current < 0) return QueuePlayResult.OrderChanged;
        var upcoming = QqMusicQueue.Following(rows, track.Title, track.Artist);
        var target = Array.FindIndex(upcoming, row => row.Key == requestedId);
        if (target < 0) return QueuePlayResult.OrderChanged;

        var result = await FollowQueueAsync(rows[current].Key, upcoming.Take(target + 1).Select(row => row.Key).ToArray(),
            key =>
            {
                var index = Array.FindIndex(rows, row => row.Key == key);
                return index >= 0 && index + 1 < rows.Length ? rows[index + 1].Key : null;
            },
            async () =>
            {
                var properties = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
                var artist = string.IsNullOrWhiteSpace(properties.Artist) ? properties.AlbumArtist : properties.Artist;
                var playing = QqMusicQueue.FindTrack(rows, properties.Title ?? "", artist ?? "");
                return playing >= 0 ? rows[playing].Key :
                    string.IsNullOrWhiteSpace(properties.Title) ? null : "unknown:" + properties.Title;
            },
            () => !_disposed && SessionFor(track) is not null && CanFollowOrder(session.GetPlaybackInfo()),
            () => RequestSkipAsync(track, true));
        if (result != QueuePlayResult.Played) return result;
        _metadataChanged = true;
        if (SessionFor(track) is not null &&
            session.GetPlaybackInfo() is { } last && last.PlaybackStatus != Playback.Playing && last.Controls.IsPlayEnabled)
            await session.TryPlayAsync();
        return result;
    }

    internal static async Task<QueuePlayResult> FollowQueueAsync(string current, IReadOnlyList<string> steps,
        Func<string, string?> nextAt, Func<Task<string?>> readCurrent, Func<bool> canContinue, Func<Task<bool>> skip,
        Func<Task>? wait = null)
    {
        wait ??= () => Task.Delay(135);
        foreach (var expected in steps)
        {
            if (!canContinue()) return QueuePlayResult.Unavailable;
            if (expected == current || await readCurrent() != current || nextAt(current) != expected)
                return QueuePlayResult.OrderChanged;
            if (!await skip()) return QueuePlayResult.Unavailable;

            string? unexpected = null;
            var arrived = false;
            for (var attempt = 0; attempt < 18; attempt++)
            {
                await wait();
                if (!canContinue()) return QueuePlayResult.Unavailable;
                var actual = await readCurrent();
                if (actual == expected)
                {
                    arrived = true;
                    break;
                }
                if (string.IsNullOrEmpty(actual) || actual == current) unexpected = null;
                else if (unexpected == actual) return QueuePlayResult.OrderChanged;
                else unexpected = actual;
            }
            if (!arrived) return QueuePlayResult.TimedOut;
            current = expected;
        }
        return QueuePlayResult.Played;
    }

    private static bool IsPlaying(Session? session) =>
        session?.GetPlaybackInfo()?.PlaybackStatus == Playback.Playing;

    private static async Task<BitmapSource?> LoadArtAsync(
        GlobalSystemMediaTransportControlsSessionMediaProperties properties)
    {
        if (properties.Thumbnail is null) return null;
        try
        {
            using var thumbnail = await properties.Thumbnail.OpenReadAsync().AsTask().ConfigureAwait(false);
            if (thumbnail.Size is 0 or > 20_000_000) return null;
            using var stream = thumbnail.AsStreamForRead();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy).ConfigureAwait(false);
            copy.Position = 0;
            return DecodeArt(copy);
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException
                                  or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    internal static BitmapSource DecodeArt(Stream stream)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 640;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void Bind(Session? selected)
    {
        if (_session is { } previous)
        {
            previous.MediaPropertiesChanged -= OnMedia;
            previous.PlaybackInfoChanged -= OnPlayback;
            previous.TimelinePropertiesChanged -= OnTimeline;
        }
        _session = selected;
        _sessionArtwork = null;
        _metadata = ("", "", "", null);
        _timelineStamp = _previousTrackStamp = null;
        _metadataChanged = true;
        if (selected is null) return;
        selected.MediaPropertiesChanged += OnMedia;
        selected.PlaybackInfoChanged += OnPlayback;
        selected.TimelinePropertiesChanged += OnTimeline;
    }

    private void OnMedia(Session sender, MediaPropertiesChangedEventArgs args)
    {
        _metadataChanged = true;
        Changed?.Invoke();
    }

    private void OnPlayback(Session sender, PlaybackInfoChangedEventArgs args) => Changed?.Invoke();
    private void OnTimeline(Session sender, TimelinePropertiesChangedEventArgs args) => Changed?.Invoke();
    private void OnCurrentSession(Manager sender, CurrentSessionChangedEventArgs args) => Changed?.Invoke();
    private void OnSessions(Manager sender, SessionsChangedEventArgs args) => Changed?.Invoke();

    public void Dispose()
    {
        _disposed = true;
        Bind(null);
        if (_manager is null) return;
        _manager.CurrentSessionChanged -= OnCurrentSession;
        _manager.SessionsChanged -= OnSessions;
    }
}
