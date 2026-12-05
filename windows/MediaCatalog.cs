using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace GroovePaper;

internal readonly record struct TrackSignature(string Title, string Artist, string Album, int Seconds)
{
    internal static TrackSignature? From(Track? track)
    {
        if (track is null) return null;
        var title = track.Title.Trim();
        var artist = track.Artist.Trim();
        var album = track.AlbumTitle.Trim();
        var seconds = track.Duration.TotalSeconds is >= 1 and <= 3600
            ? (int)Math.Round(track.Duration.TotalSeconds) : 0;
        if (title.Length is 0 or > 180 || artist.Length is 0 or > 180 || album.Length > 180 ||
            (seconds == 0 && album.Length == 0)) return null;
        return new TrackSignature(title, artist, album, seconds);
    }

    private static string Normalize(string value) =>
        Regex.Replace(value.Normalize(NormalizationForm.FormKC).Trim(), @"\s+", " ");

    internal static bool SameName(string first, string second) =>
        StringComparer.OrdinalIgnoreCase.Equals(Normalize(first), Normalize(second));

    private static string[] Credits(string artist) => Regex.Split(Normalize(artist), @"\s*[/、／]\s*|,\s+|\s+&\s+")
        .Select(credit => credit.Trim()).Where(credit => credit.Length > 0)
        .Order(StringComparer.OrdinalIgnoreCase).ToArray();

    internal bool Matches(string title, string artist, string album, double seconds)
    {
        var namesMatch = SameName(Title, title) && SameArtist(Artist, artist);
        if (!namesMatch) return false;
        if (Seconds > 0) return seconds > 0 && Math.Abs(seconds - Seconds) <= 2;
        return Album.Length > 0 && SameName(Album, album);
    }

    internal static bool SameArtist(string first, string second) => SameName(first, second) ||
        Credits(first).SequenceEqual(Credits(second), StringComparer.OrdinalIgnoreCase);
}

internal static class MediaCatalog
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = TimeSpan.FromSeconds(4),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    internal static async Task<TimedLyrics?> FindSyncedLyricsAsync(TrackSignature track, CancellationToken token)
    {
        var query = $"track_name={Escape(track.Title)}&artist_name={Escape(track.Artist)}";
        if (track.Album.Length > 0) query += "&album_name=" + Escape(track.Album);
        if (track.Seconds > 0) query += "&duration=" + track.Seconds.ToString(CultureInfo.InvariantCulture);
        using var json = await GetAsync("https://lrclib.net/api/get?" + query, token).ConfigureAwait(false);
        var row = json?.RootElement ?? default;
        var album = Text(row, "albumName");
        if (!track.Matches(Text(row, "trackName"), Text(row, "artistName"), album, Number(row, "duration")) ||
            (track.Album.Length > 0 && album.Length > 0 && !TrackSignature.SameName(track.Album, album))) return null;
        return TimedLyrics.Parse(Text(row, "syncedLyrics"));
    }

    internal static async Task<string?> FindNetEaseSongAsync(TrackSignature track, CancellationToken token)
    {
        var query = Escape(track.Title + " " + track.Artist);
        using var result = await GetAsync($"https://music.163.com/api/search/get/web?type=1&limit=15&s={query}", token)
            .ConfigureAwait(false);
        return PickNetEaseSong(result?.RootElement ?? default, track);
    }

    internal static string? PickNetEaseSong(JsonElement result, TrackSignature track)
    {
        var songs = Property(Property(result, "result"), "songs");
        if (songs.ValueKind != JsonValueKind.Array) return null;
        var matches = new Dictionary<string, bool>();
        foreach (var song in songs.EnumerateArray())
        {
            var artists = Property(song, "artists");
            var idElement = Property(song, "id");
            var id = idElement.ValueKind == JsonValueKind.Number ? idElement.GetRawText() : "";
            if (!ValidSongId(id) || artists.ValueKind != JsonValueKind.Array) continue;
            var artist = string.Join(" / ", artists.EnumerateArray().Select(row => Text(row, "name")));
            var album = Text(Property(song, "album"), "name");
            if (track.Matches(Text(song, "name"), artist, album, Number(song, "duration") / 1000))
                matches[id] = track.Album.Length > 0 && TrackSignature.SameName(track.Album, album);
        }
        var albumMatches = matches.Where(match => match.Value).Select(match => match.Key).ToArray();
        return track.Album.Length > 0 ? albumMatches.Length == 1 ? albumMatches[0] : null
            : matches.Count == 1 ? matches.Keys.First() : null;
    }

    internal static async Task<BitmapSource?> FindCoverAsync(string? songId, CancellationToken token)
    {
        if (songId is null || !ValidSongId(songId)) return null;
        using var result = await GetAsync($"https://music.163.com/api/song/detail/?ids=%5B{songId}%5D", token).ConfigureAwait(false);
        var songs = Property(result?.RootElement ?? default, "songs");
        if (songs.ValueKind != JsonValueKind.Array || songs.GetArrayLength() != 1) return null;
        var song = songs[0];
        if (Property(song, "id") is not { ValueKind: JsonValueKind.Number } id ||
            id.GetRawText() != songId) return null;
        return await NetEaseSource.LoadCoverAsync(Text(Property(song, "album"), "picUrl"), token).ConfigureAwait(false);
    }

    internal static bool ValidSongId(string id) => id.Length is > 0 and <= 18 && id.All(char.IsAsciiDigit);

    private static string Escape(string text) => Uri.EscapeDataString(text);

    private static async Task<JsonDocument?> GetAsync(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("GroovePaper/1.8");
        if (request.RequestUri?.Host == "music.163.com")
        {
            request.Headers.UserAgent.ParseAdd("Mozilla/5.0");
            request.Headers.Referrer = new Uri("https://music.163.com/");
        }
        using var response = await Client.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(body, cancellationToken: token).ConfigureAwait(false);
    }

    private static JsonElement Property(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var value) ? value : default;

    private static string Text(JsonElement row, string key) =>
        Property(row, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() ?? "" : "";

    private static double Number(JsonElement row, string key) =>
        Property(row, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var result) ? result : 0;
}
