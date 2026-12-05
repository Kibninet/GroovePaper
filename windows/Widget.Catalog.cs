using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace GroovePaper;

public partial class Widget
{
    private TrackSignature? _catalogSignature;
    private string _catalogSongId = "";
    private long _catalogObservedAt;
    private CancellationTokenSource? _catalogRequest;
    private Task<string?>? _catalogMatch;
    private Task<BitmapSource?>? _catalogCover;

    private bool ObserveCatalog(Track? track)
    {
        var signature = TrackSignature.From(track);
        var songId = track?.SongId ?? "";
        if (_catalogSignature == signature && _catalogSongId == songId) return false;
        StopCatalog();
        _catalogSignature = signature;
        _catalogSongId = songId;
        _catalogObservedAt = Stopwatch.GetTimestamp();
        return true;
    }

    private void StopCatalog()
    {
        _catalogRequest?.Cancel();
        _catalogRequest?.Dispose();
        _catalogRequest = null;
        _catalogMatch = null;
        _catalogCover = null;
    }

    private Task<string?> CatalogMatch()
    {
        if (MediaCatalog.ValidSongId(_catalogSongId)) return Task.FromResult<string?>(_catalogSongId);
        if (_catalogSignature is not { } signature) return Task.FromResult<string?>(null);
        _catalogRequest ??= new CancellationTokenSource();
        if (_catalogMatch is { IsFaulted: true } or { IsCanceled: true }) _catalogMatch = null;
        return _catalogMatch ??= MediaCatalog.FindNetEaseSongAsync(signature, _catalogRequest.Token);
    }

    private Track? ApplyCatalogCover(Track? track)
    {
        if (track is not { Art: null } ||
            (_catalogSignature is null && !MediaCatalog.ValidSongId(_catalogSongId)) ||
            Stopwatch.GetElapsedTime(_catalogObservedAt).TotalMilliseconds < 850) return track;
        _catalogRequest ??= new CancellationTokenSource();
        _catalogCover ??= LookupCoverAsync(CatalogMatch(), _catalogRequest.Token);
        return _catalogCover is { IsCompletedSuccessfully: true, Result: { } cover }
            ? track with { Art = cover } : track;
    }

    private static async Task<BitmapSource?> LookupCoverAsync(Task<string?> match, CancellationToken token)
    {
        try
        {
            return await MediaCatalog.FindCoverAsync(await match.ConfigureAwait(false), token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException or OperationCanceledException)
        {
            return null;
        }
    }
}
