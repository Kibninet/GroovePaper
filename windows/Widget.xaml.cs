using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace GroovePaper;

public partial class Widget : Window
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GroovePaper", "widget.json");

    private readonly MediaSource _media = new();
    private readonly RollingTime _elapsed = new();
    private readonly RollingTime _spineElapsed = new();
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(48) };
    private Track? _track;
    private bool _cover;
    private bool _loading;
    private bool? _requestedCover;
    private long _requestStarted;
    private TimeSpan _requestedPosition;
    private bool _queued;
    private bool _closed;
    private double _morph;
    private FaceTransition? _faceTransition;
    private ClockController? _rotation;
    private readonly List<ClockController> _bars = [];
    private static readonly Geometry EdgePlayMark = Geometry.Parse("M0,0 L8,4 0,8 Z");
    private static readonly Geometry EdgePauseMark = Geometry.Parse("M0,0 H2 V8 H0 Z M5,0 H7 V8 H5 Z");

    public Widget()
    {
        InitializeComponent();
        ElapsedHost.Content = _elapsed;
        SpineElapsedHost.Content = _spineElapsed;
        _elapsed.Set("0:00", false);
        _spineElapsed.Set("0:00", false);
        _poll.Tick += async (_, _) => await RefreshAsync();
        _clock.Tick += (_, _) => DrawTime(true);
        _media.Changed += MediaChanged;
        Loaded += Start;
        Closed += Stop;
        Restore();
        SyncAutoStart();
        PrepareFeatures();
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        StartAppearance();
        UpdateFace(false);
        if (!BeginLaunchIntro()) ApplyDockOnLoad();
        _poll.Start();
        _clock.Start();
        await RefreshAsync();
    }

    private void MediaChanged() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () => await RefreshAsync()));

    private async Task RefreshAsync()
    {
        if (_closed) return;
        if (_loading)
        {
            _queued = true;
            return;
        }

        _loading = true;
        try
        {
            do
            {
                _queued = false;
                var next = await _media.ReadAsync();
                if (!_closed) ApplyTrack(next);
            } while (_queued && !_closed);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            if (!_closed) ApplyTrack(null);
        }
        finally
        {
            _loading = false;
        }
    }

    private void ApplyTrack(Track? next)
    {
        var catalogChanged = ObserveCatalog(next);
        next = ApplyCatalogCover(next);
        var fresh = next?.Title != _track?.Title || next?.Artist != _track?.Artist || next?.SourceId != _track?.SourceId ||
            (next is { AlbumTitle.Length: > 0 } && _track is { AlbumTitle.Length: > 0 } && next.AlbumTitle != _track.AlbumTitle) ||
            (next is { SongId.Length: > 0 } && _track is { SongId.Length: > 0 } && next.SongId != _track.SongId);
        var featureTrackChanged = ListeningHistory.Key(next) != ListeningHistory.Key(_track);
        var sameTrack = _track is not null && next is not null && !fresh;
        var changeRecord = fresh && _track is { Title.Length: > 0 } && next is { Title.Length: > 0 };
        ApplyArtwork(next, changeRecord);
        _track = next;
        RefreshQueueIfChanged();
        AlbumMenu.IsEnabled = next?.AlbumId.Length > 0;
        AlbumMenu.ToolTip = next?.AlbumTitle.Length > 0 ? next.AlbumTitle : null;
        if (featureTrackChanged) FeatureTrackChanged();
        else if (catalogChanged && LyricsPopup.IsOpen && LyricsEnabled) RefreshLyrics();
        if (_shelfSelection is null && (_stage is ExchangeStage.None or ExchangeStage.Insert)) SetTrackLabels();
        TransportButton.IsEnabled = DiscButton.IsEnabled = next is not null;
        EdgePrevious.IsEnabled = EdgePlay.IsEnabled = EdgeNext.IsEnabled = next is not null;
        var cover = next?.Paused == true;
        if (_requestedCover is { } requested)
        {
            var confirmed = requested ? next?.Paused == true : next?.Playing == true;
            if (!sameTrack || confirmed || Stopwatch.GetElapsedTime(_requestStarted) > TimeSpan.FromSeconds(2.5))
                _requestedCover = null;
            else
                cover = requested;
        }
        SetFace(cover, sameTrack && _launchIntro is null);
        DrawTime(!fresh);
    }

    private void SetTrackLabels()
    {
        ArtistLabel.Text = string.IsNullOrEmpty(_track?.Artist) ? MediaPlatform.Name(_track?.SourceId ?? _media.PreferredSource) : _track.Artist;
        TitleLabel.Text = string.IsNullOrEmpty(_track?.Title)
            ? _track is null ? "等待播放" : "未提供曲名"
            : _track.Title;
    }

    private void DrawTime(bool animate)
    {
        var position = _track?.CurrentPosition() ?? TimeSpan.Zero;
        if (_requestedCover == true) position = _requestedPosition;
        ObserveFeatures(position);
        if ((_shelfSelection is not null && _shelfMotion is null) ||
            _stage is ExchangeStage.Withdraw or ExchangeStage.WaitForArtwork) return;
        var duration = _track?.Duration ?? TimeSpan.Zero;
        var elapsed = _track is { HasPosition: false } ? "−:−−" : RollingTime.Format(position);
        _elapsed.Set(elapsed, animate && SystemParameters.ClientAreaAnimation);
        if (_fanShowsCurrent && _dock == DockEdge.None)
            _spineElapsed.Set(elapsed, animate && SystemParameters.ClientAreaAnimation);
        var durationText = duration > TimeSpan.Zero ? " / " + RollingTime.Format(duration) : " / −:−−";
        if (DurationLabel.Text != durationText) DurationLabel.Text = durationText;
        ProgressFill.Width = duration > TimeSpan.Zero
            ? 44 * Math.Clamp(position / duration, 0, 1)
            : 0;
    }

    private void UpdateMotion()
    {
        var move = _track?.Playing == true && !_cover && _faceTransition is null
            && SystemParameters.ClientAreaAnimation;
        if (!move)
        {
            _rotation?.Pause();
            foreach (var bar in _bars) bar.Pause();
            return;
        }

        if (_rotation is null)
        {
            var rotation = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(5.3))
            {
                RepeatBehavior = RepeatBehavior.Forever
            }.CreateClock();
            Spin.ApplyAnimationClock(RotateTransform.AngleProperty, rotation);
            _rotation = rotation.Controller;
        }
        if (_bars.Count == 0)
        {
            var rectangles = new[] { BarOne, BarTwo, BarThree, BarFour };
            for (var index = 0; index < rectangles.Length; index++)
            {
                var bar = rectangles[index];
                var clock = new DoubleAnimation(3, 9 + index * 2, TimeSpan.FromMilliseconds(270 + 58 * index))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                }.CreateClock();
                bar.ApplyAnimationClock(FrameworkElement.HeightProperty, clock);
                if (clock.Controller is { } controller) _bars.Add(controller);
            }
        }
        _rotation?.Resume();
        foreach (var bar in _bars) bar.Resume();
    }

    private async void TogglePlayback(object sender, RoutedEventArgs args)
    {
        if (_track is null) return;
        var requested = !_cover;
        _requestedPosition = _track.CurrentPosition();
        _requestStarted = Stopwatch.GetTimestamp();
        var request = _requestStarted;
        _requestedCover = requested;
        SetFace(requested, true);
        try
        {
            if (!await _media.ToggleAsync(_track) && _requestStarted == request)
                _requestedCover = null;
            await RefreshAsync();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            if (_requestStarted == request) _requestedCover = null;
            await RefreshAsync();
        }
    }

    private void SetFace(bool cover, bool animate)
    {
        EdgePlayIcon.Data = cover || _track?.Playing != true ? EdgePlayMark : EdgePauseMark;
        if (_cover == cover)
        {
            UpdateMotion();
            return;
        }
        _cover = cover;
        UpdateFace(animate);
    }

    private void UpdateFace(bool animate)
    {
        if (_stage != ExchangeStage.None)
        {
            CoverFace.IsHitTestVisible = false;
            RecordFace.IsHitTestVisible = true;
            UpdateMotion();
            return;
        }
        CoverFace.IsHitTestVisible = _cover;
        RecordFace.IsHitTestVisible = !_cover || _fanShowsCurrent;
        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            FinishFace();
            return;
        }

        var angle = Math.IEEERemainder(Spin.Angle, 360);
        Spin.ApplyAnimationClock(RotateTransform.AngleProperty, null);
        Spin.Angle = angle;
        _rotation = null;
        if (_faceTransition is null) CompositionTarget.Rendering += AnimateFace;
        _faceTransition = new FaceTransition(_morph, DetailsBlur.Radius, angle, Stopwatch.GetTimestamp());
        SetCoverProgress(_morph);
        UpdateMotion();
    }

    private void AnimateFace(object? sender, EventArgs args)
    {
        if (_faceTransition is not { } transition) return;
        var ms = Stopwatch.GetElapsedTime(transition.Start).TotalMilliseconds;
        var turn = Math.Clamp(ms / 180, 0, 1);
        Spin.Angle = transition.Angle * Math.Pow(1 - turn, 3);
        var move = ms / (_cover ? 340 : 365);
        var target = _cover ? 1 : 0;
        var travel = _cover ? 1 - Math.Pow(1 - Math.Clamp(move, 0, 1), 2.2) : Ease(move);
        SetCoverProgress(transition.Progress + (target - transition.Progress) * travel);
        DetailsBlur.Radius = _cover
            ? (transition.Blur + (4.8 - transition.Blur) * Ease(move / .20)) * (1 - Ease((move - .30) / .70))
            : 4.8 * Ease(move / .24) * (1 - Ease((move - .48) / .52));
        if (move >= 1) FinishFace();
    }

    private void SetCoverProgress(double progress)
    {
        _morph = progress;
        CoverFace.Visibility = progress > 0 && !_fanShowsCurrent ? Visibility.Visible : Visibility.Collapsed;
        if (progress > 0)
        {
            CoverFace.Clip = progress < 1 ? CoverShape.At(progress) : null;
            CoverScale.ScaleX = CoverScale.ScaleY = (344 + 16 * progress) / 360;
            CoverTravel.X = 8 * (1 - progress);
            CoverTravel.Y = -164 * (1 - progress);
            CoverFace.Opacity = Math.Min(1, progress * 20);
        }
        ShadowTravel.Y = 180 * progress;
        DiscShadow.Opacity = (1 - progress) * (1 - _withdrawal);
    }

    private void FinishFace()
    {
        CompositionTarget.Rendering -= AnimateFace;
        _faceTransition = null;
        DetailsBlur.Radius = 0;
        SetCoverProgress(_cover ? 1 : 0);
        CoverFace.IsHitTestVisible = _cover;
        RecordFace.IsHitTestVisible = !_cover || _fanShowsCurrent;
        UpdateMotion();
    }

    private static double Ease(double value)
    {
        var t = Math.Clamp(value, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private sealed record FaceTransition(double Progress, double Blur, double Angle, long Start);

    private void ResizeWidget(object sender, DragDeltaEventArgs args)
    {
        var delta = Math.Abs(args.HorizontalChange) >= Math.Abs(args.VerticalChange)
            ? args.HorizontalChange : args.VerticalChange;
        SetSize(Width + delta);
    }

    private void ResizeWithWheel(object sender, MouseWheelEventArgs args)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        SetSize(Width + Math.Sign(args.Delta) * Math.Max(8, Width * .08));
        args.Handled = true;
    }

    private void SetSize(double size)
    {
        var workSize = ScreenWorkArea.SizeOf(this);
        var upper = Math.Max(96, Math.Min(1440, Math.Min(workSize.Width, workSize.Height) - 6));
        Width = Height = Math.Clamp(size, 96, upper);
        CardLayer.Margin = new Thickness(Width * .04);
        SizeGrip.Width = SizeGrip.Height = Math.Clamp(Width * .11, 13, 35);
        SizeGrip.Margin = new Thickness(0, 0, Width * .046, Width * .035);
        ReattachAfterSizeChange();
        ConfigureLyricsMode();
    }

    private void ApplySize(object sender, RoutedEventArgs args) =>
        SetSize(double.Parse((string)((MenuItem)sender).Tag, System.Globalization.CultureInfo.InvariantCulture));

    private void TogglePinned(object sender, RoutedEventArgs args) => Topmost = PinMenu.IsChecked;

    private void ToggleAutoStart(object sender, RoutedEventArgs args)
    {
        var applied = AutoStartMenu.IsChecked ? AutoStart.Enable() : AutoStart.Disable();
        AutoStartMenu.IsChecked = applied && AutoStart.IsEnabled;
    }

    private void SyncAutoStart()
    {
        // 换了位置或升级后仍指向旧 exe 时，改成当前这一份
        if (AutoStart.IsEnabled && !AutoStart.PointsToCurrent) AutoStart.Enable();
        AutoStartMenu.IsChecked = AutoStart.IsEnabled;
    }

    private void CloseWidget(object sender, RoutedEventArgs args) => Close();

    private void Restore()
    {
        SetSize(320);
        var work = SystemParameters.WorkArea;
        Left = work.Right - Width - 32;
        Top = work.Bottom - Height - 32;
        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath));
            if (settings is null) return;
            var minX = SystemParameters.VirtualScreenLeft;
            var minY = SystemParameters.VirtualScreenTop;
            var maxX = minX + SystemParameters.VirtualScreenWidth;
            var maxY = minY + SystemParameters.VirtualScreenHeight;
            Left = Math.Clamp(settings.Left, minX, Math.Max(minX, maxX - Width));
            Top = Math.Clamp(settings.Top, minY, Math.Max(minY, maxY - Height));
            Topmost = PinMenu.IsChecked = settings.Pinned;
            SnapMenu.IsChecked = settings.SnapEnabled;
            _restoreDock = settings.Edge;
            _edgeLyricsEnabled = settings.EdgeLyrics;
            RestoreEdgeLyricPositions(settings.EdgeLyricPositions);
            ApplyLyricColor(ParseSavedColor(settings.LyricColor));
            _paperColor = ParseSavedColor(settings.PaperColor);
            _media.PreferredSource = settings.Source ?? "";
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }
    }

    private void Stop(object? sender, EventArgs args)
    {
        _closed = true;
        EndLaunchIntro();
        StopAppearance();
        _poll.Stop();
        _clock.Stop();
        StopCatalog();
        StopSkipPreview();
        _lyricRequest?.Cancel();
        _lyricRequest?.Dispose();
        _lyricRequest = null;
        ShelfPopup.IsOpen = false;
        LyricsPopup.IsOpen = false;
        CompositionTarget.Rendering -= AnimateFace;
        CompositionTarget.Rendering -= AnimateExchange;
        _media.Changed -= MediaChanged;
        _media.Dispose();
        SaveSettings();
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Settings(
                Width, Left, Top, Topmost, SnapMenu.IsChecked, _dock, _edgeLyricsEnabled, _media.PreferredSource,
                _edgeLyricPositions, SaveColor(_lyricColor), SaveColor(_paperColor))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record Settings(double Size, double Left, double Top, bool Pinned,
                                   bool SnapEnabled = true, DockEdge Edge = DockEdge.None,
                                   bool EdgeLyrics = true, string? Source = null,
                                   Dictionary<DockEdge, EdgeLyricPosition>? EdgeLyricPositions = null,
                                   string? LyricColor = null, string? PaperColor = null);
}
