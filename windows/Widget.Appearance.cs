using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Windows.UI.ViewManagement;

namespace GroovePaper;

internal readonly record struct AcrylicTheme(Color Surface, Color Ink)
{
    // Use the opposite hue while choosing the lighter or darker ink for readable contrast.
    internal static AcrylicTheme Create(bool dark, Color accent, Color? custom)
    {
        var neutral = dark ? Color.FromRgb(30, 33, 41) : Color.FromRgb(245, 244, 241);
        var surface = custom ?? Mix(neutral, accent, dark ? .12 : .055);
        var complement = Color.FromRgb((byte)(255 - surface.R), (byte)(255 - surface.G), (byte)(255 - surface.B));
        var luminance = Luminance(surface);
        var ink = luminance > .18 ? Mix(Colors.Black, complement, .18) : Mix(Colors.White, complement, .20);
        if (Contrast(surface, ink) < 4.6)
            ink = luminance > .18 ? Colors.Black : Colors.White;
        return new AcrylicTheme(surface, ink);
    }

    internal bool Dark => Luminance(Surface) <= .18;
    internal Color Secondary
    {
        get
        {
            var muted = Mix(Ink, Surface, .31);
            return Contrast(Surface, muted) >= 4.5 ? muted : Ink;
        }
    }

    internal Brush Panel()
    {
        Color Layer(Color color, byte opacity) => Color.FromArgb(opacity, color.R, color.G, color.B);
        var brush = new LinearGradientBrush(new GradientStopCollection
        {
            new(Layer(Mix(Surface, Colors.White, Dark ? .09 : .42), 244), 0),
            new(Layer(Surface, 239), .45),
            new(Layer(Mix(Surface, Colors.Black, Dark ? .17 : .07), 241), 1)
        }, new Point(0, 0), new Point(.7, 1));
        brush.Freeze();
        return brush;
    }

    internal static bool Light(Color color) => 2 * color.R + 5 * color.G + color.B > 8 * 128;

    internal static Color Mix(Color from, Color to, double bias) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * bias),
        (byte)Math.Round(from.G + (to.G - from.G) * bias),
        (byte)Math.Round(from.B + (to.B - from.B) * bias));

    internal static Brush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte value)
        {
            var channel = value / 255d;
            return channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
        }
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }

    private static double Contrast(Color first, Color second)
    {
        var a = Luminance(first) + .05;
        var b = Luminance(second) + .05;
        return Math.Max(a, b) / Math.Min(a, b);
    }
}

public partial class Widget
{
    private AcrylicTheme _appearance;
    private Color? _paperColor;
    private UISettings? _systemAppearance;

    private void StartAppearance()
    {
        try
        {
            _systemAppearance = new UISettings();
            _systemAppearance.ColorValuesChanged += SystemAppearanceChanged;
        }
        catch (COMException)
        {
            _systemAppearance = null;
        }
        RefreshAppearance();
    }

    private void StopAppearance()
    {
        if (_systemAppearance is { } settings)
            settings.ColorValuesChanged -= SystemAppearanceChanged;
    }

    private void SystemAppearanceChanged(UISettings sender, object args) =>
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_closed && _paperColor is null) RefreshAppearance();
        }));

    private void RefreshAppearance()
    {
        var dark = AcrylicTheme.Light(SystemColors.WindowTextColor);
        var accent = SystemParameters.WindowGlassColor;
        if (_systemAppearance is { } system)
        {
            try
            {
                var foreground = system.GetColorValue(UIColorType.Foreground);
                dark = AcrylicTheme.Light(Color.FromRgb(foreground.R, foreground.G, foreground.B));
                var color = system.GetColorValue(UIColorType.Accent);
                accent = Color.FromRgb(color.R, color.G, color.B);
            }
            catch (COMException)
            {
            }
        }

        _appearance = AcrylicTheme.Create(dark, accent, _paperColor);
        var ink = _appearance.Ink;
        var secondary = _appearance.Secondary;
        Resources["Paper"] = _appearance.Panel();
        Resources["PanelInk"] = AcrylicTheme.Brush(ink);
        Resources["PanelSecondary"] = AcrylicTheme.Brush(secondary);
        Resources["PanelLine"] = AcrylicTheme.Brush(Color.FromArgb(65, ink.R, ink.G, ink.B));
        Resources["PanelGlint"] = Color.FromArgb(_appearance.Dark ? (byte)20 : (byte)56, 255, 255, 255);
        PaperRoll.SetPaperColors(ink, secondary);
        FollowAppearanceMenu.IsChecked = _paperColor is null;
        _launchIntro?.Brand.ApplyTheme(_appearance);
    }

    private void PickPaperColor(object sender, RoutedEventArgs args)
    {
        if (PickColor(_appearance.Surface) is not { } color) return;
        _paperColor = color;
        RefreshAppearance();
        SaveSettings();
    }

    private void FollowSystemAppearance(object sender, RoutedEventArgs args)
    {
        _paperColor = null;
        RefreshAppearance();
        SaveSettings();
    }
}
