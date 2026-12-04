using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GroovePaper;

internal static class LaunchTiming
{
    internal const int FrameCount = 68;
    internal const int FramesPerSecond = 30;
    internal const double RevealEnd = (double)FrameCount / FramesPerSecond;
    internal const double PanelStart = 3.76;
    internal const double End = 5.06;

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
    private const int TileSize = 256;
    private const int TilesAcross = 8;
    private const double FinishedMarkFraction = 78d / 256;
    private readonly FontFamily _font;
    private readonly BitmapSource _footage = LoadAtlas("StartupReveal.png");
    private readonly BitmapSource _inkMatte = LoadAtlas("StartupInk.png");
    private InkWord? _author;
    private InkWord? _title;
    private BitmapSource? _frame;
    private ImageBrush? _frameMask;
    private Brush _ink = Brushes.Black;
    private Pen _outline = new(Brushes.White, 1);
    private int _frameIndex = -1;
    private double _time;
    private double _pixelsPerDip;

    internal LaunchBrand(FontFamily font, AcrylicTheme theme)
    {
        _font = font;
        ApplyTheme(theme);
    }

    internal Rect Destination { get; set; }

    internal void ApplyTheme(AcrylicTheme theme)
    {
        _ink = AcrylicTheme.Brush(theme.Ink);
        var opposite = AcrylicTheme.Light(theme.Ink) ? Colors.Black : Colors.White;
        _outline = new Pen(AcrylicTheme.Brush(Color.FromArgb(200, opposite.R, opposite.G, opposite.B)), 1.15);
        _outline.Freeze();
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
        if (ActualWidth <= 0 || ActualHeight <= 0 || _time >= 4.48) return;

        var density = Math.Clamp(Math.Min(ActualWidth / 720, ActualHeight / 730), .55, 1.3);
        var hero = Math.Min(320 * density, ActualHeight * .52);
        var origin = new Point(ActualWidth / 2, ActualHeight / 2);
        if (_time < LaunchTiming.RevealEnd)
        {
            var frame = Math.Min((int)(_time * LaunchTiming.FramesPerSecond), LaunchTiming.FrameCount - 1);
            DrawLogo(drawing, origin, hero, frame);
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (_author is null || _pixelsPerDip != dpi)
        {
            _pixelsPerDip = dpi;
            _author = Word("Kibninet", 32);
            _title = Word("GrooveMusicPlayer", 39);
        }

        var author = _author;
        var title = _title!;
        var shift = LaunchTiming.Ease(_time, LaunchTiming.RevealEnd, 2.87);
        var authorRoll = LaunchTiming.Ease(_time, 2.38, 2.94);
        var titleRoll = LaunchTiming.Ease(_time, 2.99, 3.45);
        var enter = LaunchTiming.Ease(_time, LaunchTiming.PanelStart, 4.44);
        var fade = 1 - LaunchTiming.Ease(_time, 4.07, 4.47);
        var markSize = 24 * density;
        var rowWidth = markSize + (12 + author.Width) * density;
        var baseRow = origin.Y + (12 + 27 * titleRoll) * density;
        var rowMark = new Point(origin.X - (rowWidth - markSize) / 2, baseRow);
        var footer = new Point(Destination.X + Destination.Width / 2, Destination.Bottom - Destination.Height * .135);

        drawing.PushOpacity(fade);
        drawing.PushTransform(new TranslateTransform((footer.X - origin.X) * enter, (footer.Y - origin.Y) * enter));
        var shrink = 1 + (Math.Clamp(Destination.Width / (title.Width * density + 28), .2, .58) - 1) * enter;
        drawing.PushTransform(new ScaleTransform(shrink, shrink, origin.X, origin.Y));
        var atlasSize = hero + (markSize / FinishedMarkFraction - hero) * shift;
        DrawLogo(drawing, origin + (rowMark - origin) * shift, atlasSize, LaunchTiming.FrameCount - 1);
        if (authorRoll > 0)
            RollWord(drawing, author, new Point(origin.X + (rowWidth - author.Width * density) / 2, baseRow),
                density, authorRoll);
        if (titleRoll > 0)
            RollWord(drawing, title, new Point(origin.X, origin.Y - 14 * density), density, titleRoll);
        drawing.Pop();
        drawing.Pop();
        drawing.Pop();
    }

    private void DrawLogo(DrawingContext drawing, Point center, double size, int frame)
    {
        if (frame != _frameIndex)
        {
            var tile = new Int32Rect(frame % TilesAcross * TileSize, frame / TilesAcross * TileSize, TileSize, TileSize);
            _frame = new CroppedBitmap(_footage, tile);
            _frame.Freeze();
            _frameMask = new ImageBrush(new CroppedBitmap(_inkMatte, tile));
            _frameMask.Freeze();
            _frameIndex = frame;
        }
        var bounds = new Rect(center.X - size / 2, center.Y - size / 2, size, size);
        drawing.DrawImage(_frame, bounds);
        // Apply the theme to the mark while retaining the exported glass and refracted highlights.
        drawing.PushOpacityMask(_frameMask);
        drawing.DrawRectangle(_ink, null, bounds);
        drawing.Pop();
    }

    private InkWord Word(string label, double size)
    {
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(_font, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal),
            size, Brushes.Black, _pixelsPerDip);
        var geometry = text.BuildGeometry(new Point());
        geometry.Freeze();
        return new InkWord(text.WidthIncludingTrailingWhitespace, text.Height, geometry);
    }

    private void RollWord(DrawingContext drawing, InkWord word, Point center, double scale, double roll)
    {
        var width = word.Width * scale;
        var height = word.Height * scale;
        drawing.PushClip(new RectangleGeometry(new Rect(center.X - width / 2 - 3, center.Y - height / 2 - 3,
            width + 6, height + 6)));
        drawing.PushOpacity(roll);
        drawing.PushTransform(new TranslateTransform(center.X - width / 2, center.Y - height * (.5 + .88 * (1 - roll))));
        drawing.PushTransform(new ScaleTransform(scale, scale * (.64 + .36 * roll)));
        drawing.DrawGeometry(_ink, _outline, word.Geometry);
        drawing.Pop();
        drawing.Pop();
        drawing.Pop();
        drawing.Pop();
    }

    private static BitmapSource LoadAtlas(string name)
    {
        var uri = new Uri("pack://application:,,,/GroovePaper;component/Assets/" + name);
        using var stream = Application.GetResourceStream(uri)?.Stream ?? throw new FileNotFoundException(uri.ToString());
        var atlas = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (atlas.PixelWidth != TilesAcross * TileSize || atlas.PixelHeight * TilesAcross / TileSize < LaunchTiming.FrameCount)
            throw new FormatException("The startup animation frame sheet is incomplete.");
        atlas.Freeze();
        return atlas;
    }

    private sealed record InkWord(double Width, double Height, Geometry Geometry);
}
