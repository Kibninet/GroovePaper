using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;

namespace GroovePaper;

internal static class LaunchGlass
{
    // The two reference exports share a 768-unit tracing space and a 30 Hz clock.
    internal const int FrameRate = 30;
    internal const int FrameCount = 68;
    internal const double FinishedMarkFraction = .24;
    private const double Extent = 768;
    private static readonly IReadOnlyList<Layer>[] Frames = ReadFrames();

    private static readonly Brush Face = AcrylicTheme.Brush(Color.FromArgb(29, 160, 181, 207));
    private static readonly Brush Rim = AcrylicTheme.Brush(Color.FromRgb(223, 238, 255));
    private static readonly Brush Cyan = AcrylicTheme.Brush(Color.FromRgb(65, 213, 252));
    private static readonly Brush Amber = AcrylicTheme.Brush(Color.FromRgb(255, 178, 86));

    internal static void Prepare() => _ = Frames.Length;

    internal static void Draw(DrawingContext drawing, Point center, double size, double time, Brush ink)
    {
        var index = Math.Clamp((int)(time * FrameRate), 0, FrameCount - 1);
        var scale = size / Extent;
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, center.X - size / 2, center.Y - size / 2));
        foreach (var layer in Frames[index])
        {
            var (brush, opacity) = layer.Material switch
            {
                0 => (Face, 1d),
                1 => (Rim, .15), 2 => (Rim, .23), 3 => (Rim, .40), 4 => (Rim, .62),
                5 => (ink, .24), 6 => (ink, .65), 7 => (ink, 1d),
                8 => (Cyan, .49), 9 => (Cyan, .83), 10 => (Amber, .72),
                _ => throw new InvalidDataException("Unknown optical material.")
            };
            drawing.PushOpacity(opacity);
            drawing.DrawGeometry(brush, null, layer.Shape);
            drawing.Pop();
        }
        drawing.Pop();
    }

    // Keep the exact final silhouette and center as the logo moves into the byline.
    internal static void DrawMark(DrawingContext drawing, Point center, double size, Brush ink)
    {
        var shape = Frames[^1].First(layer => layer.Material == 6).Shape;
        var bounds = shape.Bounds;
        var scale = size / Math.Max(bounds.Width, bounds.Height);
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale,
            center.X - (bounds.X + bounds.Width / 2) * scale,
            center.Y - (bounds.Y + bounds.Height / 2) * scale));
        drawing.DrawGeometry(ink, null, shape);
        drawing.Pop();
    }

    private static IReadOnlyList<Layer>[] ReadFrames()
    {
        var uri = new Uri("pack://application:,,,/GroovePaper;component/Assets/LaunchGlass.paths.gz");
        using var resource = Application.GetResourceStream(uri)!.Stream;
        using var compressed = new GZipStream(resource, CompressionMode.Decompress);
        using var reader = new StreamReader(compressed);
        var frames = Enumerable.Range(0, FrameCount).Select(_ => new List<Layer>()).ToArray();
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('|', 3);
            var geometry = Geometry.Parse(fields[2]);
            geometry.Freeze();
            frames[int.Parse(fields[0])].Add(new Layer(int.Parse(fields[1]), geometry));
        }
        return frames;
    }

    private sealed record Layer(int Material, Geometry Shape);
}
