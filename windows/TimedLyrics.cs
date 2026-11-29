using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GroovePaper;

internal sealed class TimedLyrics
{
    private static readonly HttpClient Endpoint = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = TimeSpan.FromSeconds(5),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    private static readonly Regex Timestamp = new(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Offset = new(@"^\[offset:([+-]?\d+)\]\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.IgnoreCase);

    private readonly Line[] _lines;
    private TimedLyrics(Line[] lines) => _lines = lines;
    public int Count => _lines.Length;

    public static async Task<TimedLyrics?> FetchAsync(string songId, CancellationToken cancellationToken)
    {
        if (!MediaCatalog.ValidSongId(songId)) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get,
            new Uri($"https://music.163.com/api/song/lyric?id={songId}&lv=1"));
        request.Headers.Referrer = new Uri("https://music.163.com/");
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 GroovePaper/1.3");
        using var response = await Endpoint.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!json.RootElement.TryGetProperty("lrc", out var lrc) || lrc.ValueKind != JsonValueKind.Object ||
            !lrc.TryGetProperty("lyric", out var lyric) || lyric.ValueKind != JsonValueKind.String) return null;
        return Parse(lyric.GetString() ?? "");
    }

    public static TimedLyrics Parse(string text)
    {
        var lines = new SortedDictionary<long, string>();
        var offsetTag = Offset.Match(text);
        var offset = offsetTag.Success && long.TryParse(offsetTag.Groups[1].ValueSpan,
            NumberStyles.Integer, CultureInfo.InvariantCulture, out var shift) ? Math.Clamp(shift, -60000, 60000) : 0;

        foreach (var row in text.Split('\n'))
        {
            var stamps = Timestamp.Matches(row);
            if (stamps.Count == 0) continue;
            var last = stamps[^1];
            var words = row[(last.Index + last.Length)..].Trim();
            if (words.Length == 0) continue;
            foreach (Match stamp in stamps)
            {
                var minutes = int.Parse(stamp.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
                var seconds = int.Parse(stamp.Groups[2].ValueSpan, CultureInfo.InvariantCulture);
                if (seconds >= 60) continue;
                var fraction = stamp.Groups[3].Value;
                var ms = fraction.Length == 0 ? 0 : int.Parse(fraction.PadRight(3, '0'), CultureInfo.InvariantCulture);
                lines.TryAdd(Math.Max(0, (minutes * 60L + seconds) * 1000L + ms + offset), words);
            }
        }
        return new TimedLyrics(lines.Select(line => new Line(line.Key, line.Value)).ToArray());
    }

    public (string Before, string Current, string After) At(TimeSpan time)
    {
        var frame = FrameAt(time);
        return (frame.Before, frame.Current, frame.After);
    }

    internal LyricFrame FrameAt(TimeSpan time)
    {
        var low = 0;
        var high = _lines.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_lines[middle].Milliseconds <= time.TotalMilliseconds) low = middle + 1;
            else high = middle;
        }
        return new LyricFrame(low - 1, Text(low - 2), Text(low - 1), Text(low));
    }

    private string Text(int index) => index >= 0 && index < _lines.Length ? _lines[index].Text : "";

    private sealed record Line(long Milliseconds, string Text);
}

internal readonly record struct LyricFrame(int Index, string Before, string Current, string After)
{
    public string DisplayText => Current.Length > 0 ? Current : "♪";
}
