using System.Windows;
using System.Windows.Media;

namespace GroovePaper;

internal static class LaunchGlass
{
    private static readonly Brush Face = Gradient(
        (0, Color.FromArgb(38, 233, 247, 255)),
        (.38, Color.FromArgb(12, 226, 240, 255)),
        (.72, Color.FromArgb(18, 149, 172, 201)),
        (1, Color.FromArgb(32, 239, 250, 255)));

    private static readonly Brush Bevel = Gradient(
        (0, Color.FromArgb(225, 255, 255, 255)),
        (.28, Color.FromArgb(133, 217, 235, 248)),
        (.52, Color.FromArgb(72, 77, 99, 127)),
        (.76, Color.FromArgb(113, 225, 236, 250)),
        (1, Color.FromArgb(201, 245, 254, 255)));

    private static readonly Brush InnerBevel = Gradient(
        (0, Color.FromArgb(139, 255, 255, 255)),
        (.45, Color.FromArgb(38, 173, 201, 226)),
        (1, Color.FromArgb(125, 220, 236, 252)));

    private static readonly Brush Cyan = Spot(Color.FromRgb(86, 230, 255), 225);
    private static readonly Brush Amber = Spot(Color.FromRgb(255, 200, 139), 134);
    private static readonly Brush Glint = Spot(Colors.White, 226);
    private static readonly Brush Reflection = AcrylicTheme.Brush(Color.FromArgb(183, 190, 241, 255));
    private static readonly Brush RefractedInk = AcrylicTheme.Brush(Color.FromArgb(128, 34, 87, 134));

    internal static void Draw(DrawingContext drawing, Point center, double size, double time, Brush ink)
    {
        var grow = LaunchTiming.Ease(time, 0, .46);
        var dissolve = LaunchTiming.Ease(time, 1.17, 1.72);
        var outlineOpacity = LaunchTiming.Ease(time, .02, .20) * (1 - dissolve);
        var side = size * (.26 + .43 * grow);
        var corner = side * (.49 - .28 * LaunchTiming.Ease(time, .13, .6));
        var tile = new Rect(center.X - side / 2, center.Y - side / 2, side, side);
        var finalMark = size * .303;

        if (outlineOpacity > 0)
        {
            drawing.PushOpacity(outlineOpacity);
            drawing.DrawRoundedRectangle(Face, null, tile, corner, corner);
            drawing.PushClip(new RectangleGeometry(tile, corner, corner));
            var settle = LaunchTiming.Ease(time, .14, .58);
            var shift = (1 - settle) * side * .32;
            var mark = center + new Vector(shift, shift * .9);
            var width = finalMark * (1 + 1.57 * (1 - settle));
            var split = side * .012 * (1 - LaunchTiming.Ease(time, .55, 1.24));
            DrawMark(drawing, mark + new Vector(-split, split * .55), width, RefractedInk);
            DrawMark(drawing, mark + new Vector(split * .45, -split * .36), width, Reflection);
            DrawMark(drawing, mark, width, ink);
            drawing.Pop();

            drawing.DrawRoundedRectangle(null, new Pen(Bevel, side * .013), tile, corner, corner);
            var inset = side * .052;
            var inner = tile;
            inner.Inflate(-inset, -inset);
            drawing.DrawRoundedRectangle(null, new Pen(InnerBevel, side * .009), inner, corner - inset, corner - inset);

            // Draw the colored glints inside the rounded rim, clear of the face.
            var rim = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(tile, corner, corner),
                new RectangleGeometry(inner, corner - inset, corner - inset));
            drawing.PushClip(rim);
            var angle = (-.80 + 1.22 * LaunchTiming.Progress(time, .15, 1.3)) * Math.PI;
            var edge = side * .52;
            var travel = new Vector(edge * Math.Cos(angle), edge * Math.Sin(angle));
            var bright = center + travel;
            var opposite = center - travel;
            drawing.DrawEllipse(Cyan, null, bright, side * .24, side * .23);
            drawing.DrawEllipse(Amber, null, opposite, side * .21, side * .17);
            drawing.DrawEllipse(Glint, null, bright, side * .10, side * .13);
            drawing.Pop();
            drawing.Pop();
        }

        if (dissolve > 0)
        {
            drawing.PushOpacity(dissolve);
            DrawMark(drawing, center, finalMark, ink);
            drawing.Pop();
        }
    }

    internal static void DrawMark(DrawingContext drawing, Point center, double size, Brush ink)
    {
        var bounds = GrooveMark.Shape.Bounds;
        var scale = size / Math.Max(bounds.Width, bounds.Height);
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale,
            center.X - (bounds.X + bounds.Width / 2) * scale,
            center.Y - (bounds.Y + bounds.Height / 2) * scale));
        drawing.DrawGeometry(ink, null, GrooveMark.Shape);
        drawing.Pop();
    }

    private static Brush Gradient(params (double Offset, Color Color)[] stops)
    {
        var brush = new LinearGradientBrush(new GradientStopCollection(stops.Select(stop =>
            new GradientStop(stop.Color, stop.Offset))), new Point(.11, .03), new Point(.83, .97));
        brush.Freeze();
        return brush;
    }

    private static Brush Spot(Color color, byte opacity)
    {
        var brush = new RadialGradientBrush(Color.FromArgb(opacity, color.R, color.G, color.B),
            Color.FromArgb(0, color.R, color.G, color.B));
        brush.GradientStops.Insert(1, new GradientStop(Color.FromArgb((byte)(opacity / 2), color.R, color.G, color.B), .44));
        brush.Freeze();
        return brush;
    }
}
