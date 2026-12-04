using System.Windows.Media;

namespace GroovePaper;

internal static class GrooveMark
{
    internal static Geometry Shape { get; } = Create();

    private static Geometry Create()
    {
        var contour = Geometry.Parse(
            "M974.7,721.9 A367,367 0 1 0 569.2,978.7 " +
            "L665.4,705 C678,756 711,794 766.5,813 L783.2,761 " +
            "C728,737 697,690 704.8,611 L644.3,593.8 L531.6,912.8 " +
            "A311,311 0 1 1 921.1,705.6 A28,28 0 0 0 974.7,721.9 Z");
        contour.Freeze();
        return contour;
    }
}
