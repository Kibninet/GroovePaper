using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GroovePaper;

internal static class LaunchTiming
{
    internal const int MovingFrames = 51;
    internal const int FramesPerSecond = 30;
    internal const double RevealEnd = 68d / FramesPerSecond;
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
    private const int FrameSize = 640;
    private const double FinishedMarkFraction = 194d / FrameSize;
    private readonly Typeface _typeface;
    private readonly byte[][] _footage = LoadFrames();
    private InkWord? _author;
    private InkWord? _title;
    private BitmapSource? _frame;
    private ImageBrush? _frameMask;
    private Brush _ink = Brushes.Black;
    private int _frameIndex = -1;
    private double _time;

    internal LaunchBrand(FontFamily font, AcrylicTheme theme)
    {
        _typeface = new Typeface(font, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        TextOptions.SetTextHintingMode(this, TextHintingMode.Fixed);
        ApplyTheme(theme);
    }

    internal Rect Destination { get; set; }

    internal void ApplyTheme(AcrylicTheme theme)
    {
        _ink = AcrylicTheme.Brush(theme.Ink);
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
        if (ActualWidth <= 0 || ActualHeight <= 0 || _time >= 4.48) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var density = Math.Clamp(Math.Min(ActualWidth / 720, ActualHeight / 730), .55, 1.3);
        var hero = Math.Min(320 * density, Math.Min(ActualHeight * .52, FrameSize * 1.12 / dpi.PixelsPerDip));
        var origin = new Point(ActualWidth / 2, ActualHeight / 2);
        if (_time < LaunchTiming.RevealEnd)
        {
            var frame = (int)(_time * LaunchTiming.FramesPerSecond);
            if (frame < LaunchTiming.MovingFrames)
                DrawExportFrame(drawing, origin, hero, frame);
            else
                DrawSharpMark(drawing, origin, hero * FinishedMarkFraction, dpi);
            return;
        }

        var shift = LaunchTiming.Ease(_time, LaunchTiming.RevealEnd, 2.87);
        var authorRoll = LaunchTiming.Ease(_time, 2.38, 2.94);
        var titleRoll = LaunchTiming.Ease(_time, 2.99, 3.45);
        var enter = LaunchTiming.Ease(_time, LaunchTiming.PanelStart, 4.44);
        var fade = 1 - LaunchTiming.Ease(_time, 4.07, 4.47);
        var footer = new Point(Destination.X + Destination.Width / 2, Destination.Bottom - Destination.Height * .135);
        var anchor = origin + (footer - origin) * enter;
        const double titleFontSize = 39;
        const string titleLabel = "GrooveMusicPlayer";
        // IBM Plex Mono uses a 0.6 em advance. Measure the rendered words at their final device size.
        var nominalTitleWidth = titleLabel.Length * .6 * titleFontSize * density;
        var scale = density * (1 + (Math.Clamp(Destination.Width / (nominalTitleWidth + 28), .2, .58) - 1) * enter);
        var author = Word(ref _author, "Kibninet", 32 * scale, dpi.PixelsPerDip);
        var title = Word(ref _title, titleLabel, titleFontSize * scale, dpi.PixelsPerDip);
        var markSize = 24 * scale;
        var rowWidth = markSize + 12 * scale + author.WidthIncludingTrailingWhitespace;
        var baseRow = anchor.Y + (12 + 27 * titleRoll) * scale;
        var rowMark = new Point(anchor.X - (rowWidth - markSize) / 2, baseRow);
        var crispMarkSize = hero * FinishedMarkFraction + (markSize - hero * FinishedMarkFraction) * shift;
        drawing.PushOpacity(fade);
        DrawSharpMark(drawing, anchor + (rowMark - anchor) * shift, crispMarkSize, dpi);
        if (authorRoll > 0)
            RollWord(drawing, author, new Point(anchor.X + (rowWidth - author.Width) / 2, baseRow), authorRoll, dpi);
        if (titleRoll > 0)
            RollWord(drawing, title, new Point(anchor.X, anchor.Y - 14 * scale), titleRoll, dpi);
        drawing.Pop();
    }

    private void DrawExportFrame(DrawingContext drawing, Point center, double size, int frame)
    {
        if (frame != _frameIndex)
        {
            using var stream = new MemoryStream(_footage[frame], writable: false);
            var pixels = ReadBitmap(stream);
            _frame = new CroppedBitmap(pixels, new Int32Rect(0, 0, FrameSize, FrameSize));
            _frame.Freeze();
            _frameMask = new ImageBrush(new CroppedBitmap(pixels, new Int32Rect(FrameSize, 0, FrameSize, FrameSize)));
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

    private void DrawSharpMark(DrawingContext drawing, Point center, double size, DpiScale dpi)
    {
        var bounds = GrooveMark.Shape.Bounds;
        center = Snap(center, dpi);
        var scale = size / Math.Max(bounds.Width, bounds.Height);
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale,
            center.X - (bounds.X + bounds.Width / 2) * scale,
            center.Y - (bounds.Y + bounds.Height / 2) * scale));
        drawing.DrawGeometry(_ink, null, GrooveMark.Shape);
        drawing.Pop();
    }

    private FormattedText Word(ref InkWord? cache, string label, double size, double pixelsPerDip)
    {
        var em = Math.Max(1, Math.Round(size * pixelsPerDip)) / pixelsPerDip;
        if (cache is { } previous && previous.Em == em && previous.PixelsPerDip == pixelsPerDip) return previous.Text;
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            _typeface, em, _ink, null, TextFormattingMode.Display, pixelsPerDip);
        cache = new InkWord(em, pixelsPerDip, text);
        return text;
    }

    private static void RollWord(DrawingContext drawing, FormattedText word, Point center, double roll, DpiScale dpi)
    {
        var width = word.WidthIncludingTrailingWhitespace;
        var height = word.Height;
        drawing.PushClip(new RectangleGeometry(new Rect(center.X - width / 2 - 3, center.Y - height / 2 - 3,
            width + 6, height + 6)));
        drawing.PushOpacity(Math.Min(1, roll * 2.4));
        drawing.DrawText(word, Snap(new Point(center.X - width / 2, center.Y - height * (.5 + .88 * (1 - roll))), dpi));
        drawing.Pop();
        drawing.Pop();
    }

    private static Point Snap(Point position, DpiScale dpi) =>
        new(Math.Round(position.X * dpi.DpiScaleX) / dpi.DpiScaleX,
            Math.Round(position.Y * dpi.DpiScaleY) / dpi.DpiScaleY);

    private static byte[][] LoadFrames()
    {
        using var resource = OpenStartupResource("StartupReveal.zip");
        using var archive = new ZipArchive(resource, ZipArchiveMode.Read);
        var frames = new byte[LaunchTiming.MovingFrames][];
        for (var index = 0; index < frames.Length; index++)
        {
            var entry = archive.GetEntry(index.ToString("00", CultureInfo.InvariantCulture) + ".png")
                ?? throw new FormatException("The startup animation is missing a frame.");
            using var input = entry.Open();
            var bytes = new byte[checked((int)entry.Length)];
            input.ReadExactly(bytes);
            frames[index] = bytes;
        }
        return frames;
    }

    private static Stream OpenStartupResource(string name)
    {
        var uri = new Uri("pack://application:,,,/GroovePaper;component/Assets/" + name);
        return Application.GetResourceStream(uri)?.Stream ?? throw new FileNotFoundException(uri.ToString());
    }

    private static BitmapSource ReadBitmap(Stream stream)
    {
        var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        bitmap.Freeze();
        return bitmap;
    }

    private sealed record InkWord(double Em, double PixelsPerDip, FormattedText Text);
}
