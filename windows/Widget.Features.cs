using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GroovePaper;

public partial class Widget
{
    private readonly ListeningHistory _history = new(Path.Combine(Path.GetDirectoryName(SettingsPath)!, "listens.json"));
    private readonly Dictionary<string, TimedLyrics> _lyricsCache = [];
    private readonly Dictionary<(string Key, TrackSignature? Signature), TimedLyrics> _onlineLyricsCache = [];
    private CancellationTokenSource? _lyricRequest;
    private TimedLyrics? _lyrics;
    private TimedLyrics? _drawnLyrics;
    private string _lyricTrack = "";
    private bool _edgeLyricsEnabled = true;
    private bool _paperLyricsOpen;
    private bool _edgeRevealed;
    private long _edgeLastNear;
    private double LyricsScale => Width / 320.0;
    private bool LyricsEnabled => _dock == DockEdge.None ? _paperLyricsOpen : _edgeLyricsEnabled;

    private void PrepareFeatures()
    {
        LyricsPopup.CustomPopupPlacementCallback = PlaceLyrics;
        ShelfPopup.CustomPopupPlacementCallback = PlaceShelf;
        LocationChanged += (_, _) => UpdateLyricsPlacement();
        SizeChanged += (_, _) => ConfigureLyricsMode();
        DpiChanged += (_, _) => ConfigureLyricsMode();
        UpdateListenCount();
        ConfigureLyricsMode();
    }

    private async void NextTrack(object sender, RoutedEventArgs args) => await SkipTrackAsync(true);
    private async void PreviousTrack(object sender, RoutedEventArgs args) => await SkipTrackAsync(false);

    private void OpenSourceMenu(object sender, RoutedEventArgs args)
    {
        if (args.Source != SourceMenu) return;
        SourceMenu.Items.Clear();
        AddSourceChoice("", "自动");
        foreach (var source in _media.Sources) AddSourceChoice(source.Id, source.Name);
        var selected = _media.PreferredSource;
        if (selected.Length > 0 && !_media.Sources.Any(source => source.Id == selected))
            AddSourceChoice(selected, $"{MediaPlatform.Name(selected)}（未播放）");
    }

    private void AddSourceChoice(string id, string label)
    {
        var option = new MenuItem { Header = label, IsCheckable = true, IsChecked = _media.PreferredSource == id };
        option.Click += async (_, _) =>
        {
            _media.PreferredSource = id;
            await RefreshAsync();
        };
        SourceMenu.Items.Add(option);
    }

    private void PlayCurrentAlbum(object sender, RoutedEventArgs args)
    {
        if (_track is { AlbumId.Length: > 0 } track) NetEaseSource.PlayAlbum(track.AlbumId);
    }

    private async Task<bool> SkipTrackAsync(bool next)
    {
        if (_queuePlaybackPending) return false;
        _queuePlaybackPending = true;
        try
        {
            return await _media.SkipAsync(_track, next) == QueuePlayResult.Played;
        }
        catch (Exception e) when (e is COMException or TimeoutException)
        {
            return false;
        }
        finally
        {
            _queuePlaybackPending = false;
            await RefreshAsync();
        }
    }

    private void MediaKeys(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape && _launchIntro is not null)
        {
            EndLaunchIntro();
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && _editingEdgeLyrics)
        {
            SetEdgeLyricEditing(false);
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && ShelfPopup.IsOpen)
        {
            ShelfPopup.IsOpen = false;
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && LyricsPopup.IsOpen && LyricsEnabled)
        {
            SetLyricsOpen(false);
            args.Handled = true;
        }
        else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && args.Key == Key.L)
        {
            SwapLyrics();
            args.Handled = true;
        }
        else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && args.Key is Key.Left or Key.Right)
        {
            _ = SkipTrackAsync(args.Key == Key.Right);
            args.Handled = true;
        }
    }

    private void ToggleLyrics(object sender, RoutedEventArgs args) => SwapLyrics();

    private void SwapLyrics() => SetLyricsOpen(!LyricsEnabled);

    private void SetLyricsOpen(bool open)
    {
        if (!open) SetEdgeLyricEditing(false);
        if (_dock == DockEdge.None) _paperLyricsOpen = open;
        else _edgeLyricsEnabled = open;
        ApplyLyricsVisibility();
    }

    private void ApplyLyricsVisibility()
    {
        var enabled = LyricsEnabled;
        var open = !_closed && _launchIntro is null && !ShelfPopup.IsOpen &&
            (enabled || (_dock != DockEdge.None && _edgeRevealed));
        EdgeRoll.Visibility = _edgeLyricsEnabled ? Visibility.Visible : Visibility.Hidden;
        if (!enabled) _lyricRequest?.Cancel();
        if (open != LyricsPopup.IsOpen)
            LyricsPopup.IsOpen = open;
        if (open && enabled && (_lyricRequest?.IsCancellationRequested != false ||
                               _lyricTrack != ListeningHistory.Key(_track))) RefreshLyrics();
        LyricsMenu.Header = enabled ? "隐藏歌词" : "显示歌词";
    }

    private void LyricsOpened(object? sender, EventArgs args) => UpdateLyricsInput();

    private void UpdateLyricsInput()
    {
        if (LyricsPopup.IsOpen)
            ScreenWorkArea.SetClickThrough(LyricsPopup.Child, _dock != DockEdge.None && !_edgeRevealed && !_editingEdgeLyrics);
    }

    private void LyricsClosed(object? sender, EventArgs args)
    {
        _lyricRequest?.Cancel();
        SetEdgeLyricEditing(false);
    }

    private void ConfigureLyricsMode()
    {
        var edge = _dock != DockEdge.None;
        var scale = LyricsScale;
        var workspace = ScreenWorkArea.SizeOf(this);
        PaperLyricsScale.ScaleX = PaperLyricsScale.ScaleY = scale;
        EdgeLyricsScale.ScaleX = EdgeLyricsScale.ScaleY = scale;
        PaperLyrics.Width = Math.Clamp(workspace.Width * .72 / scale - 24, 146, 302);
        PaperLyrics.Visibility = edge ? Visibility.Collapsed : Visibility.Visible;
        EdgeLyrics.Visibility = edge ? Visibility.Visible : Visibility.Collapsed;
        if (ShelfPopup.IsOpen) RefreshShelf();
        if (edge)
        {
            var side = _dock is DockEdge.Left or DockEdge.Right;
            var available = workspace.Width - (side ? Width * (172d / 360) + 30 * scale : 28 * scale);
            var edgeWidth = Math.Min(workspace.Width * .72, Math.Min(available, Width * (side ? 1.55 : 1.85)));
            EdgeLyrics.Width = Math.Max(96, edgeWidth / scale);
            var align = _dock switch { DockEdge.Left => TextAlignment.Left, DockEdge.Right => TextAlignment.Right, _ => TextAlignment.Center };
            var anchor = _dock switch
            {
                DockEdge.Left => HorizontalAlignment.Left,
                DockEdge.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Center
            };
            EdgeTitle.TextAlignment = align;
            EdgeHeading.HorizontalAlignment = EdgeFooter.HorizontalAlignment = anchor;
            EdgeRoll.Align(align);
        }
        UpdateEdgeLyricMenu();
        UpdateLyricsInput();
        UpdateLyricsPlacement();
    }

    private CustomPopupPlacement[] PlaceLyrics(Size panel, Size target, Point offset)
    {
        var right = new Point(target.Width - 4, (target.Height - panel.Height) / 2);
        var left = new Point(4 - panel.Width, right.Y);
        var below = new Point((target.Width - panel.Width) / 2, target.Height - 4);
        var above = new Point(below.X, 4 - panel.Height);
        var gap = 11 * target.Width / 320;
        var discDepth = 172d / 360;
        var edge = _dock switch
        {
            DockEdge.Left => new Point(target.Width * discDepth + gap, right.Y),
            DockEdge.Right => new Point(target.Width * (1 - discDepth) - panel.Width - gap, left.Y),
            DockEdge.Top => new Point(below.X, target.Height * discDepth + gap),
            DockEdge.Bottom => new Point(above.X, target.Height * (1 - discDepth) - panel.Height - gap),
            _ => default
        };
        if (_dock != DockEdge.None)
        {
            _edgeLyricPanelSize = panel;
            if (_edgeLyricPositions.TryGetValue(_dock, out var saved) &&
                PresentationSource.FromVisual(WidgetHost) is not null)
            {
                var work = ScreenWorkArea.DeviceBounds(this);
                if (!work.IsEmpty)
                {
                    var relative = saved.ScreenOrigin(work, panel) - WidgetHost.PointToScreen(new Point());
                    return [new CustomPopupPlacement((Point)relative, PopupPrimaryAxis.None)];
                }
            }
            return [new CustomPopupPlacement(edge, _dock is DockEdge.Left or DockEdge.Right
                ? PopupPrimaryAxis.Vertical : PopupPrimaryAxis.Horizontal)];
        }
        return new[] { right, left, below, above }.Select(location =>
            new CustomPopupPlacement(location, PopupPrimaryAxis.None)).ToArray();
    }

    private void UpdateLyricsPlacement()
    {
        NudgePopup(LyricsPopup);
        NudgePopup(ShelfPopup);
    }

    private static void NudgePopup(Popup popup)
    {
        if (!popup.IsOpen) return;
        var offset = popup.HorizontalOffset;
        popup.HorizontalOffset = offset + .01;
        popup.HorizontalOffset = offset;
    }

    private void ObserveEdgeHover()
    {
        if (_dock == DockEdge.None || _editingEdgeLyrics || ShelfPopup.IsOpen || !IsLoaded ||
            !ScreenWorkArea.TryCursorPosition(out var cursor)) return;
        var near = NearDockedDisc(_dock, RenderSize, PointFromScreen(cursor));
        if (!near && _edgeLyricsEnabled && _edgeLyricPositions.ContainsKey(_dock) &&
            LyricsPopup.IsOpen && PresentationSource.FromVisual(EdgeRoll) is not null)
            near = EdgeRoll.NearCurrentLine(EdgeRoll.PointFromScreen(cursor));
        if (!near && _edgeRevealed && LyricsPopup.IsOpen && PresentationSource.FromVisual(EdgeLyrics) is not null)
        {
            var bounds = new Rect(EdgeLyrics.RenderSize);
            bounds.Inflate(9, 9);
            near = bounds.Contains(EdgeLyrics.PointFromScreen(cursor));
        }
        if (near) _edgeLastNear = Stopwatch.GetTimestamp();
        var revealed = near || (_edgeRevealed && Stopwatch.GetElapsedTime(_edgeLastNear).TotalMilliseconds < 330);
        if (_edgeRevealed == revealed) return;
        SetEdgeReveal(revealed);
        ApplyLyricsVisibility();
    }

    internal static bool NearDockedDisc(DockEdge edge, Size size, Point pointer)
    {
        var center = edge switch
        {
            DockEdge.Left => new Point(0, size.Height / 2),
            DockEdge.Right => new Point(size.Width, size.Height / 2),
            DockEdge.Top => new Point(size.Width / 2, 0),
            _ => new Point(size.Width / 2, size.Height)
        };
        var radius = Math.Min(size.Width, size.Height) * (172d / 360) + 14;
        return (pointer - center).LengthSquared <= radius * radius;
    }

    private void SetEdgeReveal(bool revealed)
    {
        if (_edgeRevealed == revealed) return;
        _edgeRevealed = revealed;
        var motion = SystemParameters.ClientAreaAnimation;
        Fade(EdgeHeading, revealed ? 1 : 0, motion);
        Fade(EdgeFooter, revealed ? 1 : 0, motion);
        EdgeHeading.IsHitTestVisible = EdgeFooter.IsHitTestVisible = revealed;
        EdgeRoll.RevealNeighbors(revealed);
        UpdateLyricsInput();
    }

    private void ObserveFeatures(TimeSpan position)
    {
        ObserveEdgeHover();
        if (_history.Observe(_track, position, _track?.Playing == true && _requestedCover != true))
        {
            UpdateListenCount();
        }
        if (LyricsPopup.IsOpen && LyricsEnabled && _lyrics is not null) DrawLyrics(position);
    }

    private void FeatureTrackChanged()
    {
        PreviousButton.IsEnabled = NextButton.IsEnabled = _track is not null;
        UpdateListenCount();
        if (LyricsPopup.IsOpen && LyricsEnabled) RefreshLyrics();
    }

    private void UpdateListenCount()
    {
        var label = $"本机收听 {_history.Count(_track)} 次";
        LyricsCount.Text = label;
        EdgeCount.Text = label;
        ListenMenu.Header = label;
    }

    private void RefreshLyrics() => _ = LoadLyricsAsync();

    private async Task LoadLyricsAsync()
    {
        _lyricRequest?.Cancel();
        _lyricRequest?.Dispose();
        var request = new CancellationTokenSource();
        _lyricRequest = request;
        var token = request.Token;
        var key = ListeningHistory.Key(_track);
        _lyricTrack = key;
        _lyrics = null;
        var heading = _track is { } track && !string.IsNullOrWhiteSpace(track.Title) ? track.Title : "歌词";
        LyricsTitle.Text = EdgeTitle.Text = heading;
        if (key.Length == 0)
        {
            LyricsMessage("等待播放");
            return;
        }
        var id = _track?.SongId ?? "";
        var signature = _catalogSignature;
        var onlineKey = (key, MediaCatalog.ValidSongId(id) ? null : signature);
        if (_lyricsCache.TryGetValue(key, out var cached) || _onlineLyricsCache.TryGetValue(onlineKey, out cached))
        {
            _lyrics = cached;
            DrawLyrics(_track?.CurrentPosition() ?? TimeSpan.Zero);
            return;
        }
        if (!MediaCatalog.ValidSongId(id) && signature is null)
        {
            LyricsMessage("可打开本地 LRC");
            return;
        }

        LyricsMessage("正在读取歌词");
        try
        {
            var result = await FindLyricsAsync(id, signature, token);
            if (_closed || token.IsCancellationRequested || !LyricsPopup.IsOpen || !LyricsEnabled || key != _lyricTrack) return;
            if (result is not { Count: > 0 })
            {
                LyricsMessage("这首歌暂无同步歌词");
                return;
            }
            _onlineLyricsCache[onlineKey] = result;
            _lyrics = result;
            DrawLyrics(_track?.CurrentPosition() ?? TimeSpan.Zero);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or JsonException or OperationCanceledException)
        {
            if (_closed || token.IsCancellationRequested || key != _lyricTrack || !LyricsPopup.IsOpen || !LyricsEnabled) return;
            LyricsMessage("歌词读取失败，稍后重试");
            try { await Task.Delay(TimeSpan.FromSeconds(30), token); }
            catch (OperationCanceledException) { return; }
            if (!_closed && !token.IsCancellationRequested && LyricsPopup.IsOpen && LyricsEnabled && key == _lyricTrack)
                RefreshLyrics();
        }
    }

    private async Task<TimedLyrics?> FindLyricsAsync(string id, TrackSignature? signature, CancellationToken token)
    {
        Exception? providerError = null;
        async Task<TimedLyrics?> TryProvider(Func<Task<TimedLyrics?>> read)
        {
            try { return await read(); }
            catch (Exception error) when (!token.IsCancellationRequested &&
                (error is IOException or HttpRequestException or JsonException or OperationCanceledException))
            {
                providerError = error;
                return null;
            }
        }
        var confirmedId = MediaCatalog.ValidSongId(id);
        if (confirmedId)
        {
            var direct = await TryProvider(() => TimedLyrics.FetchAsync(id, token));
            if (direct is { Count: > 0 }) return direct;
        }
        if (signature is { } query)
        {
            var synced = await TryProvider(() => MediaCatalog.FindSyncedLyricsAsync(query, token));
            if (synced is { Count: > 0 }) return synced;
            token.ThrowIfCancellationRequested();
            if (!confirmedId && await CatalogMatch().WaitAsync(token) is { } match)
            {
                var fallback = await TimedLyrics.FetchAsync(match, token);
                if (fallback is { Count: > 0 }) return fallback;
            }
        }
        if (providerError is not null) throw new HttpRequestException("Lyric lookup failed.", providerError);
        return null;
    }

    private void DrawLyrics(TimeSpan position)
    {
        if (_lyrics is null) return;
        if (_track?.HasPosition != true)
        {
            LyricsMessage("等待播放器提供实时进度");
            return;
        }
        var lines = _lyrics.FrameAt(position);
        ShowLyrics(lines, ReferenceEquals(_drawnLyrics, _lyrics));
        _drawnLyrics = _lyrics;
    }

    private void LyricsMessage(string message)
    {
        _drawnLyrics = null;
        ShowLyrics(new LyricFrame(-1, "", message, ""), false);
    }

    private void ShowLyrics(LyricFrame frame, bool animate)
    {
        PaperRoll.ShowFrame(frame, animate && _dock == DockEdge.None);
        EdgeRoll.ShowFrame(frame, animate && _dock != DockEdge.None);
    }

    private void OpenLyricsFile(object sender, RoutedEventArgs args)
    {
        var key = ListeningHistory.Key(_track);
        if (key.Length == 0)
        {
            if (!LyricsEnabled) SwapLyrics();
            return;
        }
        var dialog = new OpenFileDialog
        {
            Filter = "同步歌词 (*.lrc)|*.lrc",
            CheckFileExists = true,
            Title = "为当前曲目打开歌词"
        };
        if (dialog.ShowDialog(this) != true || key != ListeningHistory.Key(_track)) return;
        try
        {
            var lyrics = TimedLyrics.Parse(File.ReadAllText(dialog.FileName));
            if (lyrics.Count == 0)
            {
                if (!LyricsEnabled) SwapLyrics();
                _lyricRequest?.Cancel();
                _lyrics = null;
                LyricsMessage("LRC 中没有时间戳歌词");
                return;
            }
            _lyricsCache[key] = lyrics;
            if (!LyricsEnabled) SwapLyrics();
            else RefreshLyrics();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!LyricsEnabled) SwapLyrics();
            _lyricRequest?.Cancel();
            _lyrics = null;
            LyricsMessage("无法打开歌词文件");
        }
    }
}
