using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace GroovePaper;

public partial class Widget
{
    private DockEdge _dock;
    private DockEdge _restoreDock;
    private DiscGesture? _discGesture;
    private DispatcherTimer? _skipPreview;

    private void MoveWidget(object sender, MouseButtonEventArgs args)
    {
        if (args.LeftButton == MouseButtonState.Pressed) MoveAndSnap();
    }

    private void PrepareDiscDrag(object sender, MouseButtonEventArgs args)
    {
        var start = args.GetPosition(this);
        var (edge, room) = ScreenWorkArea.DiscGesture(this, _dock, start);
        var threshold = Math.Clamp(Width * .15, 24, 64);
        _discGesture = new DiscGesture(start, edge, Math.Clamp(room * .82, 5, threshold));
    }

    private void MoveDisc(object sender, MouseEventArgs args)
    {
        if (args.LeftButton != MouseButtonState.Pressed || _discGesture is not { } gesture) return;
        var movement = args.GetPosition(this) - gesture.Start;
        if (!gesture.Pulling && Math.Abs(movement.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(movement.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var outward = OutwardDistance(gesture.Edge, movement);
        var across = gesture.Edge is DockEdge.Left or DockEdge.Right ? movement.Y : movement.X;
        if (gesture.Pulling || (_track is not null && outward > Math.Abs(across) * 1.15))
        {
            if (!gesture.Pulling)
            {
                gesture.Pulling = true;
                FinishSkipPreview();
                if (_stage == ExchangeStage.None) _exchangeEdge = gesture.Edge;
            }
            args.Handled = true;
            if (_stage == ExchangeStage.None && SystemParameters.ClientAreaAnimation)
                SetWithdrawal(Math.Clamp(outward / gesture.Threshold, 0, 1.6) * .10);
            return;
        }

        _discGesture = null;
        args.Handled = true;
        Mouse.Capture(null);
        MoveAndSnap();
    }

    private async void ReleaseDisc(object sender, MouseButtonEventArgs args)
    {
        var gesture = _discGesture;
        _discGesture = null;
        if (gesture is not { Pulling: true }) return;
        args.Handled = true;
        Mouse.Capture(null);
        if (!CanSkip(gesture.Edge, args.GetPosition(this) - gesture.Start, gesture.Threshold))
        {
            FinishSkipPreview();
            return;
        }

        var preview = new DispatcherTimer(TimeSpan.FromMilliseconds(1350), DispatcherPriority.Normal,
            (_, _) => FinishSkipPreview(), Dispatcher);
        _skipPreview = preview;
        if (!await SkipTrackAsync(true) && _skipPreview == preview) FinishSkipPreview();
    }

    private void CancelDisc(object sender, MouseEventArgs args)
    {
        var gesture = _discGesture;
        _discGesture = null;
        if (gesture is { Pulling: true }) FinishSkipPreview();
    }

    internal static bool CanSkip(DockEdge edge, Vector movement, double threshold)
    {
        var across = edge is DockEdge.Left or DockEdge.Right ? movement.Y : movement.X;
        var outward = OutwardDistance(edge, movement);
        return outward >= threshold && outward > Math.Abs(across) * 1.15;
    }

    private static double OutwardDistance(DockEdge edge, Vector movement) => edge switch
    {
        DockEdge.Left => -movement.X,
        DockEdge.Right => movement.X,
        DockEdge.Bottom => movement.Y,
        _ => -movement.Y
    };

    private void FinishSkipPreview()
    {
        StopSkipPreview();
        if (_stage != ExchangeStage.None || _exchangeEdge == DockEdge.None) return;
        var transforms = new[] { RecordExchange, CoverDrag, DockExchange };
        var offsets = transforms.Select(item => new Vector(item.X, item.Y)).ToArray();
        _exchangeEdge = DockEdge.None;
        SetWithdrawal(0);
        if (!SystemParameters.ClientAreaAnimation) return;
        for (var i = 0; i < transforms.Length; i++)
        {
            if (offsets[i].X != 0) transforms[i].BeginAnimation(TranslateTransform.XProperty, Approach(offsets[i].X));
            if (offsets[i].Y != 0) transforms[i].BeginAnimation(TranslateTransform.YProperty, Approach(offsets[i].Y));
        }
    }

    private void StopSkipPreview()
    {
        _skipPreview?.Stop();
        _skipPreview = null;
    }

    private void ClearDiscReturn()
    {
        foreach (var transform in new[] { RecordExchange, CoverDrag, DockExchange })
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.BeginAnimation(TranslateTransform.YProperty, null);
        }
    }

    private void MoveAndSnap()
    {
        ShelfPopup.IsOpen = false;
        SetDock(DockEdge.None, true);
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Button may already have been released while giving up click capture.
        }
        if (SnapMenu.IsChecked) SetDock(ScreenWorkArea.Snap(this), true);
        UpdateLyricsPlacement();
    }

    private void ToggleDocking(object sender, RoutedEventArgs args)
    {
        var edge = SnapMenu.IsChecked ? ScreenWorkArea.Snap(this) : DockEdge.None;
        SetDock(edge, true);
    }

    private void SetDock(DockEdge edge, bool animate)
    {
        if (_dock == edge) return;
        SetEdgeLyricEditing(false);
        ShelfPopup.IsOpen = false;
        FinishSkipPreview();
        _dock = edge;
        SetEdgeReveal(false);
        SetWithdrawal(_withdrawal);
        var docked = edge != DockEdge.None;
        var motion = animate && SystemParameters.ClientAreaAnimation;
        if (docked)
        {
            Canvas.SetLeft(DockDisc, edge switch { DockEdge.Left => -172, DockEdge.Right => 188, _ => 8 });
            Canvas.SetTop(DockDisc, edge switch { DockEdge.Top => -172, DockEdge.Bottom => 188, _ => 8 });
            DockTravel.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
            DockTravel.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            if (motion)
            {
                var x = edge switch { DockEdge.Left => 18, DockEdge.Right => -18, _ => 0 };
                var y = edge switch { DockEdge.Top => 18, DockEdge.Bottom => -18, _ => 0 };
                DockTravel.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, Approach(x));
                DockTravel.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, Approach(y));
            }
        }

        CardLayer.IsHitTestVisible = !docked;
        DockLayer.IsHitTestVisible = docked;
        SizeGrip.Visibility = docked ? Visibility.Collapsed : Visibility.Visible;
        Fade(CardLayer, docked ? 0 : 1, motion);
        Fade(DockLayer, docked ? 1 : 0, motion);
        ConfigureLyricsMode();
        ApplyLyricsVisibility();
    }

    private sealed record DiscGesture(Point Start, DockEdge Edge, double Threshold)
    {
        public bool Pulling { get; set; }
    }

    private static DoubleAnimation Approach(double start) => new(start, 0, TimeSpan.FromMilliseconds(270))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop
    };

    private static void Fade(UIElement layer, double target, bool animate)
    {
        var start = layer.Opacity;
        layer.BeginAnimation(OpacityProperty, null);
        layer.Opacity = target;
        if (target > 0 || animate) layer.Visibility = Visibility.Visible;
        if (animate)
        {
            var animation = new DoubleAnimation(start, target, TimeSpan.FromMilliseconds(235))
            {
                FillBehavior = FillBehavior.Stop
            };
            animation.Completed += (_, _) =>
            {
                if (layer.Opacity == 0) layer.Visibility = Visibility.Collapsed;
            };
            layer.BeginAnimation(OpacityProperty, animation);
        }
        else if (target == 0)
        {
            layer.Visibility = Visibility.Collapsed;
        }
    }

    private void ApplyDockOnLoad(bool animate = false)
    {
        if (SnapMenu.IsChecked && _restoreDock != DockEdge.None)
            SetDock(ScreenWorkArea.Snap(this, _restoreDock), animate);
    }

    private void ReattachAfterSizeChange()
    {
        if (!IsLoaded) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (_closed) return;
            if (_dock != DockEdge.None) ScreenWorkArea.Snap(this, _dock);
            else ScreenWorkArea.KeepInWorkArea(this);
            UpdateLyricsPlacement();
        }));
    }
}
