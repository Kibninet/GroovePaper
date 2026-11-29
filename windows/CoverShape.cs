using System.Windows;
using System.Windows.Media;

namespace GroovePaper;

internal static class CoverShape
{
    public static Geometry At(double progress)
    {
        const int samples = 96;
        var left = 8 * (1 - progress);
        var width = 360 - 2 * left;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(left, 0), true, true);
            path.LineTo(new Point(360 - left, 0), true, false);
            for (var sample = samples; sample >= 0; sample--)
            {
                var fraction = (double)sample / samples;
                var discX = 172 * (2 * fraction - 1);
                var discBottom = 8 + Math.Sqrt(Math.Max(0, 172 * 172 - discX * discX));
                var cornerX = Math.Max(0, Math.Abs(360 * fraction - 180) - 127);
                var coverBottom = 307 + Math.Sqrt(Math.Max(0, 53 * 53 - cornerX * cornerX));
                path.LineTo(new Point(left + width * fraction,
                    discBottom + (coverBottom - discBottom) * progress), true, false);
            }
        }
        geometry.Freeze();
        return geometry;
    }
}
