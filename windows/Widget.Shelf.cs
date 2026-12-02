using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace GroovePaper;

public partial class Widget
{
    private readonly Dictionary<(string Id, string Cover), Task<BitmapSource?>> _queueCovers = [];
    private UpcomingTrack[] _shelfEntries = [];
    private const double FanPadding = 10;
    private FanLayout _fanLayout;
    private DockEdge _shownFanSide;
    private bool _fanShowsCurrent;
    private bool _queuePlaybackPending;
    private ShelfSelection? _shelfSelection;
    private TaskCompletionSource? _shelfMotion;

    private void ToggleShelf(object sender, RoutedEventArgs args)
    {
        if (ShelfPopup.IsOpen)
        {
            ShelfPopup.IsOpen = false;
            return;
        }
        RefreshShelf(true);
        ShelfPopup.IsOpen = true;
    }

    private void ShelfOpened(object? sender, EventArgs args)
    {
        ShiftShelfFace(_track is not null ? _fanLayout.Side : DockEdge.None);
        if (_track is not null && SystemParameters.ClientAreaAnimation)
        {
            var travel = FanVector(_fanLayout.Side) * -(_fanLayout.Diameter * .72);
            if (_dock == DockEdge.None) travel.Y = -_fanLayout.Diameter * .32;
            ShelfLiveTravel.BeginAnimation(TranslateTransform.XProperty, Approach(travel.X));
            ShelfLiveTravel.BeginAnimation(TranslateTransform.YProperty, Approach(travel.Y));
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop };
            ShelfLive.BeginAnimation(OpacityProperty, fade);
        }
        DrawTime(false);
        ApplyLyricsVisibility();
    }

    private void ShelfClosed(object? sender, EventArgs args)
    {
        FinishShelfSelection();
        ShelfPhase.Angle = 0;
        ShiftShelfFace(DockEdge.None);
        ApplyLyricsVisibility();
    }

    private void ShiftShelfFace(DockEdge side)
    {
        if (_shownFanSide == side) return;
        _shownFanSide = side;
        _fanShowsCurrent = side != DockEdge.None;
        var direction = FanVector(side);
        var floating = _fanShowsCurrent && _dock == DockEdge.None;
        var motion = SystemParameters.ClientAreaAnimation;
        CardDisc.IsHitTestVisible = DockDisc.IsHitTestVisible = !_fanShowsCurrent;
        Fade(CardDisc, floating ? 0 : 1, motion);
        Fade(DockDisc, _fanShowsCurrent && _dock != DockEdge.None ? 0 : 1, motion);
        CoverFace.Visibility = _morph > 0 && !_fanShowsCurrent ? Visibility.Visible : Visibility.Collapsed;
        RecordFace.IsHitTestVisible = !_cover || _fanShowsCurrent;
        TrackDetails.Visibility = floating ? Visibility.Collapsed : Visibility.Visible;
        if (floating)
        {
            SpineTurn.Angle = direction.X * -90;
            SpineOffset.X = direction.X * -112;
        }
        Fade(ShelfSpine, floating ? 1 : 0, motion);
    }

    private void RefreshShelf(bool animate = false, UpcomingTrack[]? entries = null)
    {
        if (_shelfSelection is not null) FinishShelfSelection();
        var current = _track;
        _shelfEntries = entries ?? _media.GetUpcoming(current);
        var size = new Size(Width, Height);
        var live = current is null ? 0 : 1;
        var layout = GetFanLayout(ScreenWorkArea.RelativeBounds(this), size, _dock, _shelfEntries.Length + live, live == 1);
        var front = layout.DiscAt(0);
        _fanLayout = layout;
        ShelfPanel.Width = layout.Size.Width;
        ShelfPanel.Height = layout.Size.Height;
        ShelfLive.Visibility = live == 1 ? Visibility.Visible : Visibility.Collapsed;
        ShelfLive.Width = ShelfLive.Height = layout.Diameter;
        ShelfLiveButton.Clip = DiscClip(layout.Diameter);
        Canvas.SetLeft(ShelfLive, front.X);
        Canvas.SetTop(ShelfLive, front.Y);
        ShelfTiles.ItemsSource = _shelfEntries.Select((entry, index) =>
        {
            var position = layout.DiscAt(index + live);
            var entrance = animate ? front - position - FanVector(layout.Side) * 9 : default;
            return new ShelfTile(entry, QueueCover(entry),
                position.X, position.Y, _shelfEntries.Length - index, layout.Diameter, entrance, index);
        }).ToArray();
        ShelfStatus.Text = "等待播放";
        ShelfStatus.Visibility = layout.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ShelfPopup.IsOpen)
        {
            ShiftShelfFace(live == 1 ? layout.Side : DockEdge.None);
            NudgePopup(ShelfPopup);
        }
    }

    private void RefreshQueueIfChanged()
    {
        if (!ShelfPopup.IsOpen || _queuePlaybackPending) return;
        var entries = _media.GetUpcoming(_track);
        if (!_shelfEntries.SequenceEqual(entries) || _fanShowsCurrent != (_track is not null))
            RefreshShelf(entries: entries);
    }

    private ImageBrush? QueueCover(UpcomingTrack entry)
    {
        if (entry.Action is QueueAction.Next or QueueAction.Previous) return null;
        var key = (entry.SongId, entry.Cover);
        if (!_queueCovers.TryGetValue(key, out var lookup))
        {
            if (_queueCovers.Count >= 24) _queueCovers.Clear();
            if (entry.Cover.Length > 0) lookup = NetEaseSource.LoadCoverAsync(entry.Cover);
            else
            {
                var match = MediaCatalog.ValidSongId(entry.SongId) ? Task.FromResult<string?>(entry.SongId)
                    : entry.Seconds is > 0 and <= 3600
                        ? MediaCatalog.FindNetEaseSongAsync(new TrackSignature(entry.Title, entry.Artist, "", entry.Seconds), default)
                        : Task.FromResult<string?>(null);
                lookup = LookupCoverAsync(match, default);
            }
            _queueCovers[key] = lookup;
        }
        var brush = new ImageBrush { Stretch = Stretch.UniformToFill };
        _ = FillQueueCoverAsync(brush, lookup);
        return brush;
    }

    private static async Task FillQueueCoverAsync(ImageBrush brush, Task<BitmapSource?> lookup) =>
        brush.ImageSource = await lookup;

    private CustomPopupPlacement[] PlaceShelf(Size panel, Size target, Point offset)
    {
        var layout = GetFanLayout(ScreenWorkArea.RelativeBounds(this), target, _dock, _fanLayout.Count,
            _track is not null && _fanLayout.Count > 0);
        return [new CustomPopupPlacement(layout.Origin + (Vector)offset, PopupPrimaryAxis.None)];
    }

    private static Vector FanVector(DockEdge side) => side switch
    {
        DockEdge.Left => new Vector(-1, 0),
        DockEdge.Right => new Vector(1, 0),
        DockEdge.Top => new Vector(0, -1),
        DockEdge.Bottom => new Vector(0, 1),
        _ => default
    };

    internal static FanLayout GetFanLayout(Rect work, Size size, DockEdge dock, int count, bool hasLive)
    {
        var side = dock switch
        {
            DockEdge.Left => DockEdge.Right,
            DockEdge.Right => DockEdge.Left,
            DockEdge.Top => DockEdge.Bottom,
            DockEdge.Bottom => DockEdge.Top,
            _ => work.Right - size.Width >= -work.Left ? DockEdge.Right : DockEdge.Left
        };
        if (dock == DockEdge.None && hasLive)
            return GetAcrylicFanLayout(work, size, side, count);
        var vertical = side is DockEdge.Top or DockEdge.Bottom;
        var forward = side is DockEdge.Right or DockEdge.Bottom;
        var width = vertical ? size.Height : size.Width;
        var cross = vertical ? size.Width : size.Height;
        var workStart = vertical ? work.Top : work.Left;
        var workEnd = vertical ? work.Bottom : work.Right;
        var crossStart = vertical ? work.Left : work.Top;
        var crossEnd = vertical ? work.Right : work.Bottom;
        var face = dock == DockEdge.None ? width - 10 : width * (172d / 360);
        var gaps = Math.Max(0, count - 1);
        var preferred = Math.Clamp(width * .72, 54, 282);
        var free = forward ? workEnd - face : width - face - workStart;
        var need = preferred * (1 + gaps * .225) + FanPadding * 2 - free;
        var roomUnderCard = width * (dock == DockEdge.None ? .38 : .21);
        var overlap = count == 0 ? -8 : Math.Max(Math.Clamp(width * .13, 14, 68), Math.Min(roomUnderCard, need));
        var hinge = forward ? face - overlap : width - face + overlap;
        var available = forward ? workEnd - hinge : hinge - workStart;
        var axisSpace = Math.Min(workEnd - workStart, Math.Max(40, available));
        var crossSpace = Math.Max(1, crossEnd - crossStart);
        var usable = Math.Max(12, axisSpace - FanPadding * 2);
        var diameter = Math.Min(preferred, Math.Min(usable / (1 + gaps * .225), Math.Max(12, crossSpace - 36)));
        var step = Math.Min(diameter * .305, (usable - diameter) / Math.Max(1, gaps));
        var rise = Math.Min(4, diameter * .023);
        var length = count == 0 ? Math.Min(152, axisSpace) : diameter + step * gaps + FanPadding * 2;
        var breadth = count == 0 ? Math.Min(44, crossSpace) : diameter + rise * gaps + FanPadding * 2;
        var a = Math.Clamp(forward ? hinge : hinge - length, workStart, Math.Max(workStart, workEnd - length));
        var b = Math.Clamp(cross * (dock == DockEdge.None ? .44 : .50) - breadth / 2,
            crossStart, Math.Max(crossStart, crossEnd - breadth));
        var origin = vertical ? new Point(b, a) : new Point(a, b);
        var dimensions = vertical ? new Size(breadth, length) : new Size(length, breadth);
        return new FanLayout(side, origin, dimensions, diameter, step, rise, count);
    }

    private static FanLayout GetAcrylicFanLayout(Rect work, Size size, DockEdge side, int count)
    {
        const double cardInset = 12;
        var forward = side == DockEdge.Right;
        var gaps = count - 1;
        var desired = Math.Clamp(size.Width * .72, 54, 282);
        var seam = forward ? size.Width - cardInset : cardInset;
        var outside = forward ? work.Right - seam : seam - work.Left;
        var needed = Math.Min(54, desired) * (.5 + gaps * .225) + FanPadding;
        if (outside < needed)
            seam += (forward ? -1 : 1) * Math.Min(size.Width * .27, needed - outside);
        outside = forward ? work.Right - seam : seam - work.Left;
        var inside = forward ? seam - work.Left : work.Right - seam;
        var available = Math.Max(12, outside - FanPadding);
        var diameter = Math.Min(desired, Math.Min(available / (.5 + gaps * .225),
            Math.Max(12, Math.Min(work.Height - 36, (inside - FanPadding) * 2))));
        var step = Math.Min(diameter * .305, (available - diameter / 2) / Math.Max(gaps, 1));
        var rise = Math.Min(4, diameter * .023);
        var length = diameter + step * gaps + FanPadding * 2;
        var breadth = diameter + rise * gaps + FanPadding * 2;
        var x = forward ? seam - diameter / 2 - FanPadding : seam + diameter / 2 + FanPadding - length;
        var y = size.Height / 2 - diameter / 2 - FanPadding - gaps * rise;
        var origin = new Point(Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - length)),
            Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - breadth)));
        return new FanLayout(side, origin, new Size(length, breadth), diameter, step, rise, count);
    }

    private void ShelfDiscLoaded(object sender, RoutedEventArgs args)
    {
        if (!SystemParameters.ClientAreaAnimation ||
            sender is not Grid { DataContext: ShelfTile tile } disc ||
            tile.Entrance == default) return;
        var travel = new TranslateTransform();
        disc.RenderTransform = travel;
        var delay = TimeSpan.FromMilliseconds(90 + 36 * tile.Index);
        DoubleAnimation Arrive(double from) => new(from, 0, TimeSpan.FromMilliseconds(320))
        {
            BeginTime = delay,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        travel.BeginAnimation(TranslateTransform.XProperty, Arrive(tile.Entrance.X));
        travel.BeginAnimation(TranslateTransform.YProperty, Arrive(tile.Entrance.Y));
        // Keep each disc invisible during its stagger, when its animation clock is inactive.
        var opacity = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        opacity.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        opacity.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(delay)));
        opacity.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(delay + TimeSpan.FromMilliseconds(215)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        disc.IsHitTestVisible = false;
        opacity.Completed += (_, _) => disc.IsHitTestVisible = true;
        disc.BeginAnimation(OpacityProperty, opacity);
    }

    private static EllipseGeometry DiscClip(double diameter) =>
        new(new Point(diameter / 2, diameter / 2), diameter / 2, diameter / 2);

    private async void PlayShelfTrack(object sender, RoutedEventArgs args)
    {
        if (_queuePlaybackPending || sender is not Button { DataContext: ShelfTile tile }) return;
        if (!tile.CanPlay)
        {
            ShelfStatus.Text = "当前播放器未开放后台切歌";
            ShelfStatus.Visibility = Visibility.Visible;
            return;
        }
        _queuePlaybackPending = true;
        var selection = new ShelfSelection(tile, ShelfTiles.ItemContainerGenerator.ContainerFromItem(tile) as UIElement, _track);
        _shelfSelection = selection;
        var result = QueuePlayResult.Unavailable;
        ShelfStatus.Text = "正在切歌…";
        ShelfStatus.Visibility = Visibility.Visible;
        try
        {
            try
            {
                result = tile.SkipControl
                    ? await _media.SkipAsync(selection.Before, !tile.PreviousControl)
                    : await _media.TryPlayQueuedTrackAsync(selection.Before, tile.Entry.SongId);
            }
            catch (COMException)
            {
            }
            catch (TimeoutException)
            {
                result = QueuePlayResult.TimedOut;
            }

            if (_closed || !ShelfPopup.IsOpen) return;
            await RefreshAsync();
            if (result == QueuePlayResult.Played && SystemParameters.ClientAreaAnimation)
            {
                for (var attempt = 0; attempt < 8 && _loading && _shelfSelection == selection; attempt++)
                    await Task.Delay(60);
                if (_shelfSelection == selection && ShelfTrackArrived(selection, _track))
                {
                    ShelfStatus.Visibility = Visibility.Collapsed;
                    await PromoteShelfDiscAsync(selection);
                }
            }
        }
        finally
        {
            if (_shelfSelection == selection) FinishShelfSelection();
            _queuePlaybackPending = false;
            if (!_closed) RefreshQueueIfChanged();
        }
        if (_closed || !ShelfPopup.IsOpen) return;
        ShelfStatus.Visibility = result == QueuePlayResult.Played ? Visibility.Collapsed : Visibility.Visible;
        if (result != QueuePlayResult.Played)
        {
            ShelfStatus.Text = result switch
            {
                QueuePlayResult.OrderChanged => "播放顺序已变化，已停止切歌",
                QueuePlayResult.TimedOut => "暂未收到播放器的切歌确认",
                _ => "当前播放器的后台切歌不可用"
            };
        }
    }

    private static bool ShelfTrackArrived(ShelfSelection selection, Track? current)
    {
        if (selection.Before is not { } before || current is null || current.SourceId != before.SourceId ||
            !MediaSource.ConfirmedSkip(before, current, next: true)) return false;
        var tile = selection.Tile;
        if (tile.SkipControl) return true;
        if (current.SourceId == MediaPlatform.NetEaseId && current.SongId.Length > 0)
            return current.SongId == tile.Entry.SongId;
        return TrackSignature.SameName(current.Title, tile.Entry.Title) &&
            TrackSignature.SameName(current.Artist, tile.Entry.Artist);
    }

    private async Task PromoteShelfDiscAsync(ShelfSelection selection)
    {
        var tile = selection.Tile;
        var front = _fanLayout.DiscAt(0);
        var from = new Point(tile.X, tile.Y) - front;
        var direction = FanVector(_fanLayout.Side);
        var lift = new Vector(direction.Y == 0 ? 0 : -1, direction.X == 0 ? 0 : -1)
            * Math.Min(8, tile.Diameter * .045);
        var retreat = direction * (-tile.Diameter * .18) - lift * .6;

        Canvas.SetLeft(ShelfOutgoing, front.X);
        Canvas.SetTop(ShelfOutgoing, front.Y);
        ShelfOutgoingArt.Fill = ShelfCurrentArt.Fill;
        ShelfOutgoingPhase.Angle = ShelfPhase.Angle;
        ShelfOutgoing.Visibility = Visibility.Visible;
        if (selection.Container is { } original) original.Visibility = Visibility.Hidden;

        ShelfCurrentArt.Fill = RecordArt.Fill ?? (tile.Cover?.ImageSource is not null ? tile.Cover : null);
        ShelfPhase.Angle = -Math.IEEERemainder(ShelfSpin.Angle, 360);
        ShelfLiveButton.IsHitTestVisible = false;

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _shelfMotion = done;
        SetTrackLabels();
        DrawTime(false);
        var raised = from + lift + direction * Math.Min(5, tile.Diameter * .03);
        var x = ShelfSlide(from.X, raised.X, lift.X * .18);
        var y = ShelfSlide(from.Y, raised.Y, lift.Y * .18);
        x.Completed += (_, _) => done.TrySetResult();
        ShelfLiveTravel.BeginAnimation(TranslateTransform.XProperty, x);
        ShelfLiveTravel.BeginAnimation(TranslateTransform.YProperty, y);
        ShelfOutgoingTravel.BeginAnimation(TranslateTransform.XProperty, ShelfRetreat(retreat.X));
        ShelfOutgoingTravel.BeginAnimation(TranslateTransform.YProperty, ShelfRetreat(retreat.Y));
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(250))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        ShelfOutgoing.BeginAnimation(OpacityProperty, fade);

        try { await done.Task.WaitAsync(TimeSpan.FromMilliseconds(900)); }
        catch (TimeoutException) { /* Reveal the confirmed track even if the animation clock did not finish. */ }
    }

    private static DoubleAnimationUsingKeyFrames ShelfSlide(double from, double raised, double settle)
    {
        var travel = new DoubleAnimationUsingKeyFrames();
        travel.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        travel.KeyFrames.Add(new EasingDoubleKeyFrame(raised, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(72)),
            new SineEase { EasingMode = EasingMode.EaseOut }));
        travel.KeyFrames.Add(new EasingDoubleKeyFrame(settle, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(310)),
            new CubicEase { EasingMode = EasingMode.EaseInOut }));
        travel.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        return travel;
    }

    private static DoubleAnimation ShelfRetreat(double distance) => new(0, distance, TimeSpan.FromMilliseconds(270))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
    };

    private void FinishShelfSelection()
    {
        var selection = _shelfSelection;
        _shelfSelection = null;
        ShelfCurrentArt.Fill = RecordArt.Fill;
        if (selection is not null)
        {
            SetTrackLabels();
            DrawTime(false);
        }
        if (_shelfMotion is not { } motion) return;
        _shelfMotion = null;
        foreach (var travel in new[] { ShelfLiveTravel, ShelfOutgoingTravel })
        {
            travel.BeginAnimation(TranslateTransform.XProperty, null);
            travel.BeginAnimation(TranslateTransform.YProperty, null);
        }
        ShelfOutgoing.Visibility = Visibility.Collapsed;
        ShelfOutgoing.BeginAnimation(OpacityProperty, null);
        ShelfOutgoingArt.Fill = null;
        ShelfLiveButton.IsHitTestVisible = true;
        if (selection?.Container is { } original) original.Visibility = Visibility.Visible;
        motion.TrySetResult();
    }

    private sealed record ShelfSelection(ShelfTile Tile, UIElement? Container, Track? Before);

    internal readonly record struct FanLayout(DockEdge Side, Point Origin, Size Size, double Diameter, double Step, double Rise, int Count)
    {
        internal Point DiscAt(int index)
        {
            var axis = Side is DockEdge.Left or DockEdge.Top ? Count - 1 - index : index;
            var along = FanPadding + axis * Step;
            var across = FanPadding + (Count - 1 - index) * Rise;
            return Side is DockEdge.Top or DockEdge.Bottom ? new Point(across, along) : new Point(along, across);
        }
    }

    private sealed record ShelfTile(UpcomingTrack Entry, ImageBrush? Cover,
        double X, double Y, int Z, double Diameter, Vector Entrance, int Index)
    {
        public bool CanPlay => Entry.Action != QueueAction.Preview;
        public bool SkipControl => Entry.Action is QueueAction.Next or QueueAction.Previous;
        public bool PreviousControl => Entry.Action == QueueAction.Previous;
        public string Title => Entry.Title;
        public EllipseGeometry DiscClip => Widget.DiscClip(Diameter);
        public string Tip => SkipControl ? Title
            : CanPlay ? $"后台切到  ·  {Title}\n{Entry.Artist}" : $"播放队列  ·  {Title}\n{Entry.Artist}";
    }
}
