using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace GroovePaper;

internal sealed class RollingTime : StackPanel
{
    private readonly List<Digit> _digits = [];
    private string _value = "";

    public RollingTime() => Orientation = Orientation.Horizontal;

    public void Set(string value, bool animate)
    {
        if (value == _value) return;
        var extra = value.Length - _value.Length;
        if (extra > 0)
        {
            for (var index = 0; index < extra; index++)
            {
                var digit = new Digit();
                digit.Set(value[index], false);
                _digits.Insert(index, digit);
                Children.Insert(index, digit);
            }
        }
        else if (extra < 0)
        {
            Children.RemoveRange(0, -extra);
            _digits.RemoveRange(0, -extra);
        }

        for (var index = Math.Max(0, extra); index < value.Length; index++)
            if (value[index] != _value[index - extra])
                _digits[index].Set(value[index], animate && char.IsAsciiDigit(value[index]));
        _value = value;
        AutomationProperties.SetName(this, value);
    }

    public static string Format(TimeSpan time) => string.Create(CultureInfo.InvariantCulture,
        $"{(long)Math.Max(time.TotalMinutes, 0)}:{time.Seconds:00}");

    private sealed class Digit : Grid
    {
        private const double Travel = 16;
        private readonly TextBlock _outgoing = new();
        private readonly TextBlock _incoming = new();
        private readonly TranslateTransform _up = new();
        private readonly TranslateTransform _fromBelow = new();

        public Digit()
        {
            Width = 9.6;
            Height = 22;
            ClipToBounds = true;
            _outgoing.RenderTransform = _up;
            _incoming.RenderTransform = _fromBelow;
            _outgoing.TextAlignment = TextAlignment.Center;
            _incoming.TextAlignment = TextAlignment.Center;
            _outgoing.VerticalAlignment = VerticalAlignment.Center;
            _incoming.VerticalAlignment = VerticalAlignment.Center;
            Children.Add(_outgoing);
            Children.Add(_incoming);
        }

        public void Set(char character, bool animate)
        {
            _outgoing.Text = _incoming.Text;
            _incoming.Text = character.ToString();
            if (!animate)
            {
                Move(_outgoing, _up, 0, 0, 0, 0, false);
                Move(_incoming, _fromBelow, 0, 0, 1, 1, false);
                return;
            }
            Move(_outgoing, _up, 0, -Travel, 1, 0, true);
            Move(_incoming, _fromBelow, Travel, 0, 0, 1, true);
        }

        private static void Move(TextBlock text, TranslateTransform transform, double from,
                                 double to, double startOpacity, double endOpacity, bool animate)
        {
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            text.BeginAnimation(OpacityProperty, null);
            transform.Y = to;
            text.Opacity = endOpacity;
            if (!animate) return;
            var duration = TimeSpan.FromMilliseconds(160);
            transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, to, duration)
            {
                FillBehavior = FillBehavior.Stop,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            text.BeginAnimation(OpacityProperty, new DoubleAnimation(startOpacity, endOpacity, duration)
            {
                FillBehavior = FillBehavior.Stop
            });
        }
    }
}
