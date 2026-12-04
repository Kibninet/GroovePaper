using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GroovePaper;

public partial class Widget
{
    private ExchangeStage _stage;
    private long _exchangeStarted;
    private double _fromWithdrawal;
    private double _withdrawal;
    private DockEdge _exchangeEdge;
    private bool _withdrawingCover;
    private BitmapSource? _shownArt;
    private BitmapSource? _nextArt;

    private void ApplyArtwork(Track? next, bool changeRecord)
    {
        _nextArt = next?.Art;
        if (_shelfSelection is not null || _launchIntro is not null)
        {
            if (_stage != ExchangeStage.None) EndExchange();
            ShowArtwork(_nextArt);
            return;
        }
        if (next is null || !SystemParameters.ClientAreaAnimation)
        {
            EndExchange();
            ShowArtwork(_nextArt);
            return;
        }

        if (changeRecord)
        {
            if (_stage is ExchangeStage.Withdraw or ExchangeStage.WaitForArtwork) return;
            StopSkipPreview();
            ClearDiscReturn();
            _fromWithdrawal = _withdrawal;
            if (_stage == ExchangeStage.None) CompositionTarget.Rendering += AnimateExchange;
            _stage = ExchangeStage.Withdraw;
            _exchangeStarted = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering -= AnimateFace;
            _faceTransition = null;
            DetailsBlur.Radius = 0;
            _withdrawingCover = _dock == DockEdge.None && _exchangeEdge != DockEdge.None && _morph >= .7;
            if (!_withdrawingCover) SetCoverProgress(0);
            CoverFace.IsHitTestVisible = false;
            RecordFace.IsHitTestVisible = true;
        }
        else if (_stage is ExchangeStage.None or ExchangeStage.Insert)
        {
            ShowArtwork(_nextArt);
        }
    }

    private void AnimateExchange(object? sender, EventArgs args)
    {
        var ms = Stopwatch.GetElapsedTime(_exchangeStarted).TotalMilliseconds;
        switch (_stage)
        {
            case ExchangeStage.Withdraw:
                var pull = Math.Clamp(ms / 200, 0, 1);
                SetWithdrawal(_fromWithdrawal + (1 - _fromWithdrawal) * pull * pull);
                if (pull < 1) return;
                if (_withdrawingCover)
                {
                    _withdrawingCover = false;
                    SetCoverProgress(0);
                }
                _stage = ExchangeStage.WaitForArtwork;
                _exchangeStarted = Stopwatch.GetTimestamp();
                return;

            case ExchangeStage.WaitForArtwork:
                if (ms < 24 || (_nextArt is null && ms < 225)) return;
                ShowArtwork(_nextArt);
                SetTrackLabels();
                _stage = ExchangeStage.Insert;
                _exchangeStarted = Stopwatch.GetTimestamp();
                return;

            case ExchangeStage.Insert:
                var feed = Math.Clamp(ms / 350, 0, 1);
                SetWithdrawal(Math.Pow(1 - feed, 3));
                if (feed < 1) return;
                EndExchange();
                if (_cover && _dock == DockEdge.None) UpdateFace(true);
                else FinishFace();
                return;
        }
    }

    private void SetWithdrawal(double amount)
    {
        _withdrawal = amount;
        RecordExchange.X = _exchangeEdge switch { DockEdge.Left => -360 * amount, DockEdge.Right => 360 * amount, _ => 0 };
        RecordExchange.Y = _exchangeEdge switch
        {
            DockEdge.Left or DockEdge.Right => 0,
            DockEdge.Bottom => 377 * amount,
            _ => -189 * amount
        };
        CoverDrag.X = RecordExchange.X;
        CoverDrag.Y = _exchangeEdge switch { DockEdge.Top => -365 * amount, DockEdge.Bottom => 377 * amount, _ => 0 };
        DockExchange.X = _dock switch { DockEdge.Left => -184 * amount, DockEdge.Right => 184 * amount, _ => 0 };
        DockExchange.Y = _dock switch { DockEdge.Top => -184 * amount, DockEdge.Bottom => 184 * amount, _ => 0 };
        DiscShadow.Opacity = (1 - _morph) * (1 - amount);
        TrackDetails.Opacity = 1 - Math.Min(1, amount * 1.22);
    }

    private void EndExchange()
    {
        CompositionTarget.Rendering -= AnimateExchange;
        StopSkipPreview();
        _stage = ExchangeStage.None;
        _exchangeEdge = DockEdge.None;
        _withdrawingCover = false;
        SetWithdrawal(0);
    }

    private void ShowArtwork(BitmapSource? art)
    {
        if (ReferenceEquals(art, _shownArt)) return;
        _shownArt = art;
        var brush = art is null ? null : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        brush?.Freeze();
        RecordArt.Fill = DockArt.Fill = brush;
        if (_shelfSelection is null) ShelfCurrentArt.Fill = brush;
        CoverArt.Background = brush;
    }

    private enum ExchangeStage { None, Withdraw, WaitForArtwork, Insert }
}
