using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace GroovePaper;

internal enum DockEdge { None, Left, Right, Top, Bottom }

internal static class ScreenWorkArea
{
    public static DockEdge Snap(Window window, DockEdge requested = DockEdge.None)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0 || !GetWindowRect(handle, out var rect)) return DockEdge.None;
        if (!TryWorkArea(handle, out var work)) return DockEdge.None;
        var scale = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        var threshold = 24 * Math.Max(scale.M11, scale.M22);
        var side = requested != DockEdge.None ? requested : Nearest(
            rect.Left - work.Left, work.Right - rect.Right, rect.Top - work.Top, work.Bottom - rect.Bottom, threshold);
        if (side == DockEdge.None) return side;

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        var x = side switch
        {
            DockEdge.Left => work.Left,
            DockEdge.Right => work.Right - width,
            _ => Math.Clamp(rect.Left, work.Left, Math.Max(work.Left, work.Right - width))
        };
        var y = side switch
        {
            DockEdge.Top => work.Top,
            DockEdge.Bottom => work.Bottom - height,
            _ => Math.Clamp(rect.Top, work.Top, Math.Max(work.Top, work.Bottom - height))
        };
        return SetWindowPos(handle, 0, x, y, 0, 0, 0x0015) ? side : DockEdge.None;
    }

    public static Size SizeOf(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var transform = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformFromDevice;
        if (handle == 0 || transform is null || !TryWorkArea(handle, out var work)) return SystemParameters.WorkArea.Size;
        return new Size((work.Right - work.Left) * transform.Value.M11, (work.Bottom - work.Top) * transform.Value.M22);
    }

    public static Rect RelativeBounds(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0 || !TryWorkArea(handle, out var work))
            return new Rect(0, 0, SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
        return new Rect(window.PointFromScreen(new Point(work.Left, work.Top)),
            window.PointFromScreen(new Point(work.Right, work.Bottom)));
    }

    public static Rect DeviceBounds(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        return handle != 0 && TryWorkArea(handle, out var work)
            ? new Rect(new Point(work.Left, work.Top), new Point(work.Right, work.Bottom))
            : Rect.Empty;
    }

    public static Rect DeviceMonitorBounds(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        return handle != 0 && TryMonitor(handle, out var monitor)
            ? new Rect(new Point(monitor.Bounds.Left, monitor.Bounds.Top), new Point(monitor.Bounds.Right, monitor.Bounds.Bottom))
            : Rect.Empty;
    }

    public static bool PlaceOverlay(Window window, Rect bounds)
    {
        var handle = new WindowInteropHelper(window).Handle;
        return handle != 0 && SetWindowPos(handle, 0, (int)bounds.X, (int)bounds.Y,
            (int)bounds.Width, (int)bounds.Height, 0x0014);
    }

    public static (DockEdge Edge, double Room) DiscGesture(Window window, DockEdge dock, Point start)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var scale = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        if (!TryMonitor(handle, out var monitor) || !GetWindowRect(handle, out var rect))
            return (dock == DockEdge.None ? DockEdge.Top : dock, double.PositiveInfinity);

        var work = monitor.Work;
        var edge = dock != DockEdge.None ? dock : Nearest(
            rect.Left - work.Left, work.Right - rect.Right, rect.Top - work.Top, work.Bottom - rect.Bottom,
            double.PositiveInfinity);
        var screen = window.PointToScreen(start);
        var bounds = monitor.Bounds;
        var room = edge switch
        {
            DockEdge.Left => (screen.X - bounds.Left) / scale.M11,
            DockEdge.Right => (bounds.Right - 1 - screen.X) / scale.M11,
            DockEdge.Bottom => (bounds.Bottom - 1 - screen.Y) / scale.M22,
            _ => (screen.Y - bounds.Top) / scale.M22
        };
        return (edge, room);
    }

    public static void KeepInWorkArea(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0 || !GetWindowRect(handle, out var rect) || !TryWorkArea(handle, out var work)) return;
        var x = Math.Clamp(rect.Left, work.Left, Math.Max(work.Left, work.Right - (rect.Right - rect.Left)));
        var y = Math.Clamp(rect.Top, work.Top, Math.Max(work.Top, work.Bottom - (rect.Bottom - rect.Top)));
        if (x != rect.Left || y != rect.Top) SetWindowPos(handle, 0, x, y, 0, 0, 0x0015);
    }

    public static void SetClickThrough(Visual element, bool enabled)
    {
        if (PresentationSource.FromVisual(element) is not HwndSource source) return;
        const int extendedStyle = -20;
        const long transparent = 0x20;
        var current = GetWindowLongPtr(source.Handle, extendedStyle).ToInt64();
        var target = enabled ? current | transparent : current & ~transparent;
        if (target != current) SetWindowLongPtr(source.Handle, extendedStyle, new nint(target));
    }

    public static bool TryCursorPosition(out Point screen)
    {
        var found = GetCursorPos(out var cursor);
        screen = new Point(cursor.X, cursor.Y);
        return found;
    }

    private static bool TryWorkArea(nint handle, out NativeRect work)
    {
        var found = TryMonitor(handle, out var info);
        work = info.Work;
        return found;
    }

    private static bool TryMonitor(nint handle, out MonitorInfo info)
    {
        var monitor = MonitorFromWindow(handle, 2);
        info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return monitor != 0 && GetMonitorInfo(monitor, ref info);
    }

    internal static DockEdge Nearest(int left, int right, int top, int bottom, double threshold)
    {
        var edges = new[] { (DockEdge.Left, left), (DockEdge.Right, right), (DockEdge.Top, top), (DockEdge.Bottom, bottom) };
        var nearest = edges.MinBy(edge => Math.Abs(edge.Item2));
        return Math.Abs(nearest.Item2) <= threshold ? nearest.Item1 : DockEdge.None;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Bounds, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect rect);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
