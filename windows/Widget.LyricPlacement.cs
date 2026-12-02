using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace GroovePaper;

internal readonly record struct EdgeLyricPosition(double X, double Y)
{
    internal bool IsValid() => double.IsFinite(X) && double.IsFinite(Y) && X is >= 0 and <= 1 && Y is >= 0 and <= 1;

    internal static EdgeLyricPosition FromScreen(Rect work, Size panel, Point origin)
    {
        var space = Travel(work, panel);
        return new EdgeLyricPosition(
            space.Width == 0 ? 0 : Math.Clamp((origin.X - work.Left) / space.Width, 0, 1),
            space.Height == 0 ? 0 : Math.Clamp((origin.Y - work.Top) / space.Height, 0, 1));
    }

    internal Point ScreenOrigin(Rect work, Size panel)
    {
        var space = Travel(work, panel);
        return new Point(work.Left + X * space.Width, work.Top + Y * space.Height);
    }

    private static Size Travel(Rect work, Size panel) =>
        new(Math.Max(0, work.Width - panel.Width), Math.Max(0, work.Height - panel.Height));
}

public partial class Widget
{
    private Dictionary<DockEdge, EdgeLyricPosition> _edgeLyricPositions = [];
    private bool _editingEdgeLyrics;
    private Size _edgeLyricPanelSize;
    private Vector? _lyricDragAnchor;
    private EdgeLyricPosition? _positionBeforeLyricDrag;
    private bool _lyricsMoved;

    private void ToggleEdgeLyricEditing(object sender, RoutedEventArgs args)
    {
        if (_dock == DockEdge.None) return;
        var enable = !_editingEdgeLyrics;
        SetEdgeLyricEditing(enable);
        if (enable)
        {
            _edgeLyricsEnabled = true;
            ApplyLyricsVisibility();
        }
    }

    private void SetEdgeLyricEditing(bool editing)
    {
        if (_editingEdgeLyrics == editing) return;
        _editingEdgeLyrics = editing;
        if (!editing && EdgeLyricsGrip.IsDragging) EdgeLyricsGrip.CancelDrag();
        EdgeLyricsGrip.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        if (editing) SetEdgeReveal(false);
        UpdateEdgeLyricMenu();
        UpdateLyricsInput();
    }

    private void UpdateEdgeLyricMenu()
    {
        EdgeLyricsPositionMenu.Visibility = _dock == DockEdge.None ? Visibility.Collapsed : Visibility.Visible;
        EditLyricsPositionMenu.Header = _editingEdgeLyrics ? "结束调整" : "拖动调整";
        ResetLyricsPositionMenu.IsEnabled = _edgeLyricPositions.ContainsKey(_dock);
    }

    private void ResetEdgeLyricPosition(object sender, RoutedEventArgs args)
    {
        SetEdgeLyricEditing(false);
        if (!_edgeLyricPositions.Remove(_dock)) return;
        UpdateEdgeLyricMenu();
        NudgePopup(LyricsPopup);
        SaveSettings();
    }

    private void StartLyricDrag(object sender, DragStartedEventArgs args)
    {
        if (!_editingEdgeLyrics || LyricsPopup.Child is not { } popup ||
            PresentationSource.FromVisual(popup) is null || !ScreenWorkArea.TryCursorPosition(out var cursor)) return;
        _lyricDragAnchor = cursor - popup.PointToScreen(new Point());
        _positionBeforeLyricDrag = _edgeLyricPositions.TryGetValue(_dock, out var position) ? position : null;
        _lyricsMoved = false;
    }

    private void MoveLyricDrag(object sender, DragDeltaEventArgs args)
    {
        if (!_editingEdgeLyrics || _lyricDragAnchor is not { } anchor ||
            !ScreenWorkArea.TryCursorPosition(out var cursor)) return;
        MoveLyricsTo(cursor - anchor);
    }

    private void MoveLyricsTo(Point screenOrigin)
    {
        var work = ScreenWorkArea.DeviceBounds(this);
        if (work.IsEmpty || _edgeLyricPanelSize.Width <= 0 || _edgeLyricPanelSize.Height <= 0) return;
        var position = EdgeLyricPosition.FromScreen(work, _edgeLyricPanelSize, screenOrigin);
        _edgeLyricPositions[_dock] = position;
        _lyricsMoved = true;
        NudgePopup(LyricsPopup);
    }

    private void CompleteLyricDrag(object sender, DragCompletedEventArgs args)
    {
        _lyricDragAnchor = null;
        if (!_lyricsMoved) return;
        _lyricsMoved = false;
        if (args.Canceled)
        {
            if (_positionBeforeLyricDrag is { } before) _edgeLyricPositions[_dock] = before;
            else _edgeLyricPositions.Remove(_dock);
            NudgePopup(LyricsPopup);
        }
        else SaveSettings();
        SetEdgeLyricEditing(false);
        UpdateEdgeLyricMenu();
    }

    private void RestoreEdgeLyricPositions(Dictionary<DockEdge, EdgeLyricPosition>? positions)
    {
        if (positions is null) return;
        foreach (var (edge, position) in positions)
            if (edge is DockEdge.Left or DockEdge.Right or DockEdge.Top or DockEdge.Bottom && position.IsValid())
                _edgeLyricPositions[edge] = position;
    }
}
