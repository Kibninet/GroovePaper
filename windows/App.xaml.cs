using System.Windows;
using System.Windows.Input;

namespace GroovePaper;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        InputManager.Current.PreProcessInput += TrackFocusInput;
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        InputManager.Current.PreProcessInput -= TrackFocusInput;
        base.OnExit(e);
    }

    private static void TrackFocusInput(object sender, PreProcessInputEventArgs e)
    {
        var input = e.StagingItem.Input;
        if (input.RoutedEvent == Keyboard.PreviewKeyDownEvent)
            FocusCues.Current.KeyboardActive = true;
        else if (input.RoutedEvent == Mouse.PreviewMouseDownEvent || input.RoutedEvent == Stylus.PreviewStylusDownEvent
                 || input.RoutedEvent == UIElement.PreviewTouchDownEvent)
            FocusCues.Current.KeyboardActive = false;
    }
}

public sealed class FocusCues : DependencyObject
{
    public static FocusCues Current { get; } = new();
    public static readonly DependencyProperty KeyboardActiveProperty =
        DependencyProperty.Register(nameof(KeyboardActive), typeof(bool), typeof(FocusCues));

    public bool KeyboardActive
    {
        get => (bool)GetValue(KeyboardActiveProperty);
        internal set { if (value != KeyboardActive) SetValue(KeyboardActiveProperty, value); }
    }
}
