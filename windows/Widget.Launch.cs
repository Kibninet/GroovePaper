using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace GroovePaper;

public partial class Widget
{
    private LaunchIntro? _launchIntro;

    private bool BeginLaunchIntro()
    {
        if (!SystemParameters.ClientAreaAnimation || _closed) return false;
        var monitor = ScreenWorkArea.DeviceMonitorBounds(this);
        if (monitor.IsEmpty || CardLayer.ActualWidth <= 0) return false;

        Window? overlay = null;
        try
        {
            var brand = new LaunchBrand((FontFamily)FindResource("Mono"), _appearance);
            overlay = new Window
            {
                Owner = this,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = Left,
                Top = Top,
                Width = 64,
                Height = 64,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                IsHitTestVisible = false,
                Content = brand
            };
            overlay.SourceInitialized += (_, _) => ScreenWorkArea.SetClickThrough(overlay, true);
            overlay.Show();
            if (!ScreenWorkArea.PlaceOverlay(overlay, monitor))
            {
                overlay.Close();
                return false;
            }

            var corner = CardLayer.PointToScreen(new Point());
            var opposite = CardLayer.PointToScreen(new Point(CardLayer.ActualWidth, CardLayer.ActualHeight));
            brand.Destination = new Rect(overlay.PointFromScreen(corner), overlay.PointFromScreen(opposite));
            _launchIntro = new LaunchIntro(overlay, brand, Stopwatch.GetTimestamp());
            CardLayer.IsHitTestVisible = false;
            SizeGrip.Visibility = Visibility.Collapsed;
            DrawLaunchFrame(0);
            CompositionTarget.Rendering += RenderLaunchIntro;
            return true;
        }
        catch (Exception error) when (error is IOException or FormatException or InvalidOperationException
                                      or System.ComponentModel.Win32Exception)
        {
            if (overlay?.IsVisible == true) overlay.Close();
            return false;
        }
    }

    private void RenderLaunchIntro(object? sender, EventArgs args)
    {
        if (_launchIntro is not { } intro) return;
        var seconds = Stopwatch.GetElapsedTime(intro.Started).TotalSeconds;
        if (seconds >= LaunchTiming.End || !SystemParameters.ClientAreaAnimation)
        {
            EndLaunchIntro();
            return;
        }
        DrawLaunchFrame(seconds);
    }

    private void DrawLaunchFrame(double seconds)
    {
        var arrival = LaunchTiming.Ease(seconds, LaunchTiming.LandingStart, LaunchTiming.InkFadeEnd);
        CardLayer.Opacity = LaunchTiming.Ease(arrival, 0, .68);
        // Reveal the surface downwards, leaving room around its edge for the acrylic shadow.
        const double bleed = 30;
        if (arrival < 1)
        {
            var curtain = CardLayer.Clip as RectangleGeometry ?? new RectangleGeometry();
            curtain.Rect = new Rect(-bleed, -bleed, CardLayer.ActualWidth + 2 * bleed,
                (CardLayer.ActualHeight + 2 * bleed) * LaunchTiming.Ease(arrival, 0, .74));
            CardLayer.Clip = curtain;
        }
        else CardLayer.Clip = null;
        LaunchDiscTravel.Y = -188 * (1 - arrival);
        LaunchCoverTravel.Y = -360 * (1 - arrival);
        TrackDetails.Opacity = LaunchTiming.Ease(seconds, LaunchTiming.Seated, LaunchTiming.End);
        _launchIntro?.Brand.ShowFrame(seconds);
    }

    private void EndLaunchIntro()
    {
        if (_launchIntro is not { } intro) return;
        _launchIntro = null;
        CompositionTarget.Rendering -= RenderLaunchIntro;
        if (intro.Overlay.IsVisible) intro.Overlay.Close();
        if (_closed) return;

        LaunchDiscTravel.Y = LaunchCoverTravel.Y = 0;
        CardLayer.Clip = null;
        CardLayer.Opacity = TrackDetails.Opacity = 1;
        CardLayer.IsHitTestVisible = true;
        SizeGrip.Visibility = Visibility.Visible;
        ApplyDockOnLoad(true);
        ApplyLyricsVisibility();
    }

    private sealed record LaunchIntro(Window Overlay, LaunchBrand Brand, long Started);
}
