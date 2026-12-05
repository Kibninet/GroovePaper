using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace GroovePaper;

internal static class LaunchTiming
{
    internal const double RevealEnd = (double)LaunchGlass.FrameCount / LaunchGlass.FrameRate;
    internal const double LandingStart = 3.35;
    internal const double Seated = LandingStart + .36;
    internal const double InkFadeEnd = Seated + .22;
    internal const double End = InkFadeEnd + .08;

    internal static double Progress(double time, double from, double until) =>
        Math.Clamp((time - from) / (until - from), 0, 1);

    internal static double Ease(double time, double from, double until)
    {
        var progress = Progress(time, from, until);
        return progress * progress * (3 - 2 * progress);
    }
}

internal sealed class LaunchBrand : FrameworkElement
{
    private readonly Typeface _authorFace;
    private readonly Typeface _titleFace;
    private InkWord? _author;
    private InkWord? _title;
    private AcrylicTheme _theme;
    private Brush _ink = Brushes.Black;
    private Color _carvedInk;
    private Brush _cutShade = Brushes.Black;
    private Brush _cutLight = Brushes.White;
    private double _time;

    internal LaunchBrand(FontFamily font, AcrylicTheme theme)
    {
        LaunchGlass.Prepare();
        _authorFace = new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        _titleFace = new Typeface(font, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        TextOptions.SetTextHintingMode(this, TextHintingMode.Fixed);
        ApplyTheme(theme);
    }

    internal Rect Destination { get; set; }

    internal void ApplyTheme(AcrylicTheme theme)
    {
        _theme = theme;
        _ink = AcrylicTheme.Brush(theme.Ink);
        _carvedInk = AcrylicTheme.Mix(theme.Ink, theme.Surface, theme.Dark ? .38 : .49);
        _cutShade = AcrylicTheme.Brush(Color.FromArgb(theme.Dark ? (byte)200 : (byte)130, 5, 9, 16));
        _cutLight = AcrylicTheme.Brush(Color.FromArgb(theme.Dark ? (byte)146 : (byte)216, 255, 255, 255));
        _author = _title = null;
        InvalidateVisual();
    }

    internal void ShowFrame(double seconds)
    {
        _time = seconds;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (ActualWidth <= 0 || ActualHeight <= 0 || _time >= LaunchTiming.InkFadeEnd) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var panelSize = Math.Min(Destination.Width, Destination.Height);
        if (panelSize <= 0) return;
        var hero = Math.Min(panelSize * 1.22, Math.Min(ActualWidth, ActualHeight) * .68);
        var origin = new Point(ActualWidth / 2, ActualHeight / 2);
        if (_time < LaunchTiming.RevealEnd)
        {
            LaunchGlass.Draw(drawing, Snap(origin, dpi), hero, _time, _ink);
            return;
        }

        var shift = LaunchTiming.Ease(_time, LaunchTiming.RevealEnd, 2.68);
        var authorRoll = LaunchTiming.Ease(_time, LaunchTiming.RevealEnd, 2.69);
        var titleRoll = LaunchTiming.Ease(_time, 2.71, 3.04);
        var enter = LaunchTiming.Ease(_time, LaunchTiming.LandingStart, LaunchTiming.Seated);
        var engraved = LaunchTiming.Ease(enter, .60, .98);
        var fade = 1 - LaunchTiming.Ease(_time, LaunchTiming.Seated, LaunchTiming.InkFadeEnd);
        var footer = new Point(Destination.X + Destination.Width / 2, Destination.Bottom - panelSize * .097);
        var anchor = origin + (footer - origin) * enter;
        const double titleFontSize = 24;
        const string titleLabel = "GrooveMusicPlayer";
        // Size both states against the actual acrylic, including on wide and high-DPI desktops.
        var scale = panelSize / 320 * (1 - .53 * enter);
        var author = Word(ref _author, _authorFace, "Kibninet", 20 * scale, dpi.PixelsPerDip);
        var title = Word(ref _title, _titleFace, titleLabel, titleFontSize * scale, dpi.PixelsPerDip);
        var markSize = 16 * scale;
        var rowWidth = markSize + 6 * scale + author.WidthIncludingTrailingWhitespace;
        var baseRow = anchor.Y + (4 + 10 * titleRoll) * scale;
        var rowMark = new Point(anchor.X - (rowWidth - markSize) / 2, baseRow);
        var heroMark = hero * LaunchGlass.FinishedMarkFraction;
        var currentMark = heroMark + (markSize - heroMark) * shift;
        var markCenter = Snap(anchor + (rowMark - anchor) * shift, dpi);
        var face = engraved > 0 ? AcrylicTheme.Brush(AcrylicTheme.Mix(_theme.Ink, _carvedInk, engraved)) : _ink;

        drawing.PushOpacity(fade);
        if (engraved > 0)
        {
            drawing.PushOpacity(engraved);
            var bevel = new Vector(.65 / dpi.DpiScaleX, .95 / dpi.DpiScaleY);
            LaunchGlass.DrawMark(drawing, markCenter - bevel, currentMark, _cutShade);
            LaunchGlass.DrawMark(drawing, markCenter + bevel, currentMark, _cutLight);
            drawing.Pop();
        }
        LaunchGlass.DrawMark(drawing, markCenter, currentMark, face);
        if (authorRoll > 0)
            RollWord(drawing, author, new Point(markCenter.X + currentMark / 2 + 6 * scale + author.Width / 2,
                baseRow), authorRoll, engraved, face, dpi);
        if (titleRoll > 0)
            RollWord(drawing, title, new Point(anchor.X, anchor.Y - 12 * scale), titleRoll, engraved, face, dpi);
        drawing.Pop();
    }

    private FormattedText Word(ref InkWord? cache, Typeface typeface, string label, double size, double pixelsPerDip)
    {
        var em = Math.Max(1, Math.Round(size * pixelsPerDip)) / pixelsPerDip;
        if (cache is { } previous && previous.Em == em && previous.PixelsPerDip == pixelsPerDip) return previous.Text;
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, em, _ink, null, TextFormattingMode.Display, pixelsPerDip);
        cache = new InkWord(em, pixelsPerDip, text);
        return text;
    }

    private void RollWord(DrawingContext drawing, FormattedText word, Point center, double roll,
                          double engraved, Brush face, DpiScale dpi)
    {
        var width = word.WidthIncludingTrailingWhitespace;
        var height = word.Height;
        var position = Snap(new Point(center.X - width / 2, center.Y - height * (.5 + .88 * (1 - roll))), dpi);
        drawing.PushClip(new RectangleGeometry(new Rect(center.X - width / 2 - 3, center.Y - height / 2 - 3,
            width + 6, height + 6)));
        drawing.PushOpacity(Math.Min(1, roll * 2.4));
        if (engraved > 0)
        {
            drawing.PushOpacity(engraved);
            var bevel = new Vector(.45 / dpi.DpiScaleX, .72 / dpi.DpiScaleY);
            word.SetForegroundBrush(_cutShade);
            drawing.DrawText(word, position - bevel);
            word.SetForegroundBrush(_cutLight);
            drawing.DrawText(word, position + bevel);
            drawing.Pop();
        }
        word.SetForegroundBrush(face);
        drawing.DrawText(word, position);
        drawing.Pop();
        drawing.Pop();
    }

    private static Point Snap(Point position, DpiScale dpi) =>
        new(Math.Round(position.X * dpi.DpiScaleX) / dpi.DpiScaleX,
            Math.Round(position.Y * dpi.DpiScaleY) / dpi.DpiScaleY);

    private sealed record InkWord(double Em, double PixelsPerDip, FormattedText Text);
}
