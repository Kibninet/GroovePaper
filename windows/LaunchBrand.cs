using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace GroovePaper;

internal static class LaunchTiming
{
    internal const double RevealEnd = 2.27;
    internal const double PanelStart = 3.86;
    internal const double PanelFull = 4.50;
    internal const double InscriptionSeated = 4.66;
    internal const double InkFadeStart = 5.36;
    internal const double InkFadeEnd = 6.16;
    internal const double DropStart = 6.06;
    internal const double DropEnd = 6.72;
    internal const double End = 6.88;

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
    private const double MarkFraction = .303;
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
        var density = Math.Clamp(Math.Min(ActualWidth / 720, ActualHeight / 730), .55, 1.3);
        var hero = Math.Min(320 * density, ActualHeight * .52);
        var origin = new Point(ActualWidth / 2, ActualHeight / 2);
        if (_time < LaunchTiming.RevealEnd)
        {
            LaunchGlass.Draw(drawing, Snap(origin, dpi), hero, _time, _ink);
            return;
        }

        var shift = LaunchTiming.Ease(_time, LaunchTiming.RevealEnd, 2.87);
        var authorRoll = LaunchTiming.Ease(_time, 2.38, 2.94);
        var titleRoll = LaunchTiming.Ease(_time, 2.99, 3.45);
        var enter = LaunchTiming.Ease(_time, LaunchTiming.PanelStart, LaunchTiming.InscriptionSeated);
        var engraved = LaunchTiming.Ease(_time, 4.12, LaunchTiming.InscriptionSeated);
        var fade = 1 - LaunchTiming.Ease(_time, LaunchTiming.InkFadeStart, LaunchTiming.InkFadeEnd);
        var footer = new Point(Destination.X + Destination.Width / 2, Destination.Bottom - Destination.Height * .167);
        var anchor = origin + (footer - origin) * enter;
        const double titleFontSize = 39;
        const string titleLabel = "GrooveMusicPlayer";
        var nominalTitleWidth = titleLabel.Length * .6 * titleFontSize * density;
        var scale = density * (1 + (Math.Clamp(Destination.Width / (nominalTitleWidth + 28), .20, .58) - 1) * enter);
        var author = Word(ref _author, _authorFace, "Kibninet", 32 * scale, dpi.PixelsPerDip);
        var title = Word(ref _title, _titleFace, titleLabel, titleFontSize * scale, dpi.PixelsPerDip);
        var markSize = 24 * scale;
        var rowWidth = markSize + 12 * scale + author.WidthIncludingTrailingWhitespace;
        var baseRow = anchor.Y + (12 + 27 * titleRoll) * scale;
        var rowMark = new Point(anchor.X - (rowWidth - markSize) / 2, baseRow);
        var currentMark = hero * MarkFraction + (markSize - hero * MarkFraction) * shift;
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
            RollWord(drawing, author, new Point(anchor.X + (rowWidth - author.Width) / 2, baseRow), authorRoll, engraved, face, dpi);
        if (titleRoll > 0)
            RollWord(drawing, title, new Point(anchor.X, anchor.Y - 14 * scale), titleRoll, engraved, face, dpi);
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
            var bevel = new Vector(1 / dpi.DpiScaleX, 1 / dpi.DpiScaleY);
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
