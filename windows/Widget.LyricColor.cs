using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace GroovePaper;

public partial class Widget
{
    private readonly int[] _customColorPalette = Enumerable.Repeat(0x00FFFFFF, 16).ToArray();
    private Color? _lyricColor;

    private void PickLyricColor(object sender, RoutedEventArgs args)
    {
        var initial = (_dock == DockEdge.None ? PaperRoll : EdgeRoll).HighlightColor;
        if (PickColor(initial) is not { } color) return;
        ApplyLyricColor(color);
        SaveSettings();
    }

    private Color? PickColor(Color initial)
    {
        var palette = GCHandle.Alloc(_customColorPalette, GCHandleType.Pinned);
        try
        {
            var options = new NativeColorDialog
            {
                Size = (uint)Marshal.SizeOf<NativeColorDialog>(),
                Owner = new WindowInteropHelper(this).Handle,
                Selected = (uint)(initial.R | (initial.G << 8) | (initial.B << 16)),
                CustomColors = palette.AddrOfPinnedObject(),
                Flags = UseSelectedColor | ExpandCustomControls
            };
            return ChooseColor(ref options)
                ? Color.FromRgb((byte)options.Selected, (byte)(options.Selected >> 8), (byte)(options.Selected >> 16))
                : null;
        }
        finally
        {
            palette.Free();
        }
    }

    private void ResetLyricColor(object sender, RoutedEventArgs args)
    {
        ApplyLyricColor(null);
        SaveSettings();
    }

    private void ApplyLyricColor(Color? color)
    {
        _lyricColor = color;
        PaperRoll.SetTextColor(color);
        EdgeRoll.SetTextColor(color);
        ResetLyricColorMenu.IsEnabled = color.HasValue;
    }

    private static string? SaveColor(Color? color) => color is { } rgb ? $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}" : null;

    private static Color? ParseSavedColor(string? value)
    {
        if (value is not { Length: 7 } || value[0] != '#' ||
            !uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
            return null;
        return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    private const uint UseSelectedColor = 0x00000001;
    private const uint ExpandCustomControls = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeColorDialog
    {
        public uint Size;
        public nint Owner, Instance;
        public uint Selected;
        public nint CustomColors;
        public uint Flags;
        public nint Data, Hook, Template;
    }

    [DllImport("comdlg32.dll", EntryPoint = "ChooseColorW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChooseColor(ref NativeColorDialog options);
}
