using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace GroovePaper;

public sealed class LyricsRoll : FrameworkElement
{
    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(LyricsRoll),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty NeighborOpacityProperty = DependencyProperty.Register(
        nameof(NeighborOpacity), typeof(double), typeof(LyricsRoll),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private LyricFrame _frame = new(-1, "", "", "");
    private LyricFrame? _previous;
    private int _direction;
    private TextAlignment _alignment = TextAlignment.Center;
    private Rect _currentLineBounds = Rect.Empty;
    private Color? _textColor;
    private Color _paperInk = Color.FromRgb(37, 37, 37);
    private Color _paperSecondary = Color.FromRgb(114, 115, 113);

    public bool EdgeStyle { get; set; }
    internal Color HighlightColor => _textColor ?? (EdgeStyle ? Colors.White : _paperInk);
    private double Progress => (double)GetValue(ProgressProperty);
    private double NeighborOpacity => EdgeStyle ? (double)GetValue(NeighborOpacityProperty) : 1;

    internal bool NearCurrentLine(Point position)
    {
        if (_currentLineBounds.IsEmpty) return false;
        var bounds = _currentLineBounds;
        bounds.Inflate(6, 5);
        return bounds.Contains(position);
    }

    internal void RevealNeighbors(bool reveal)
    {
        var start = NeighborOpacity;
        var target = reveal ? 1d : 0d;
        BeginAnimation(NeighborOpacityProperty, null);
        SetValue(NeighborOpacityProperty, target);
        if (start != target && SystemParameters.ClientAreaAnimation)
            BeginAnimation(NeighborOpacityProperty, new DoubleAnimation(start, target, TimeSpan.FromMilliseconds(185))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    internal void Align(TextAlignment alignment)
    {
        if (_alignment == alignment) return;
        _alignment = alignment;
        InvalidateVisual();
    }

    internal void SetTextColor(Color? color)
    {
        if (_textColor == color) return;
        _textColor = color;
        InvalidateVisual();
    }

    internal void SetPaperColors(Color ink, Color secondary)
    {
        _paperInk = ink;
        _paperSecondary = secondary;
        InvalidateVisual();
    }

    internal void ShowFrame(LyricFrame frame, bool animate)
    {
        if (frame == _frame && (animate || _previous is null)) return;
        var direction = frame.Index - _frame.Index;
        // Both transport seeks and a new song can replace all three lines at once.
        var step = animate && Math.Abs(direction) == 1 && SystemParameters.ClientAreaAnimation;
        _previous = step ? _frame : null;
        _direction = direction;
        _frame = frame;
        AutomationProperties.SetName(this, frame.DisplayText);
        BeginAnimation(ProgressProperty, null);
        if (step)
        {
            BeginAnimation(ProgressProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(285))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        _currentLineBounds = Rect.Empty;
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        drawing.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        var progress = Progress;
        if (_previous is { } previous && progress < 1)
        {
            var leaving = _direction > 0 ? previous.Before : previous.After;
            DrawLine(drawing, leaving, -_direction, -2 * _direction, progress, 1 - progress);
            DrawLine(drawing, previous.DisplayText, 0, -_direction, progress, previous.Index < 0 ? NeighborOpacity : 1);
            DrawLine(drawing, _frame.DisplayText, _direction, 0, progress, _frame.Index < 0 ? NeighborOpacity : 1);
            var entering = _direction > 0 ? _frame.After : _frame.Before;
            DrawLine(drawing, entering, 2 * _direction, _direction, progress, progress);
        }
        else
        {
            DrawLine(drawing, _frame.Before, -1, -1, 1);
            DrawLine(drawing, _frame.DisplayText, 0, 0, 1, _frame.Index < 0 ? NeighborOpacity : 1);
            DrawLine(drawing, _frame.After, 1, 1, 1);
        }
        drawing.Pop();
    }

    private void DrawLine(DrawingContext drawing, string text, int start, int end, double progress, double opacity = 1)
    {
        var emphasis = Mix(start == 0 ? 1 : 0, end == 0 ? 1 : 0, progress);
        opacity *= Mix(NeighborOpacity, 1, emphasis);
        if (text.Length == 0 || opacity <= 0) return;
        var fontSize = Mix(EdgeStyle ? 14 : 12, EdgeStyle ? 21 : 16, emphasis);
        var highlight = HighlightColor;
        var foreground = _textColor is { } custom
            ? Color.FromArgb(170, custom.R, custom.G, custom.B)
            : EdgeStyle ? Color.FromArgb(221, 244, 242, 234) : _paperSecondary;
        var ink = new SolidColorBrush(Color.FromArgb(
            (byte)(Mix(foreground.A, highlight.A, emphasis) * opacity),
            (byte)Mix(foreground.R, highlight.R, emphasis),
            (byte)Mix(foreground.G, highlight.G, emphasis),
            (byte)Mix(foreground.B, highlight.B, emphasis)));
        var font = new Typeface(TextBlock.GetFontFamily(this), FontStyles.Normal,
            emphasis >= .5 ? FontWeights.Medium : FontWeights.Normal, FontStretches.Normal);
        var line = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            font, fontSize, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            TextAlignment = _alignment,
            MaxTextWidth = ActualWidth,
            MaxLineCount = 2,
            Trimming = TextTrimming.CharacterEllipsis
        };
        var slot = Mix(start, end, progress);
        var y = ActualHeight * (.5 + .34 * slot) - line.Height / 2;
        drawing.DrawText(line, new Point(0, y));
        if (EdgeStyle && emphasis >= .45)
        {
            var width = Math.Min(ActualWidth, line.Width);
            var x = _alignment switch
            {
                TextAlignment.Left => 0,
                TextAlignment.Right => ActualWidth - width,
                _ => (ActualWidth - width) / 2
            };
            _currentLineBounds.Union(new Rect(x, y, width, line.Height));
        }
    }

    private static double Mix(double start, double end, double progress) => start + (end - start) * progress;
}
