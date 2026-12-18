using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Converge.Views;

// The window side of full screen, shared by the main window and popped-out session
// windows: the window state, and the bar at the top (mstsc's connection bar). The
// bar shows for a moment when full screen starts, then while the pointer is at the
// top edge of the screen or on the bar, or always while pinned. Minimizing from
// full screen comes back to full screen. Whether the window is in full screen is
// the view model's; this follows it and reports when the window leaves full screen
// some other way (the system's own shortcut, a monitor change).
internal sealed class FullScreenSupport
{
    private readonly Window _window;
    private readonly Control _bar;
    private readonly ToggleButton _pin;
    private readonly Func<bool> _isFullScreen;
    private readonly Action _leftFullScreen;

    // How long the bar shows when full screen starts
    private readonly DispatcherTimer _barIntro = new() { Interval = TimeSpan.FromSeconds(2) };

    // The window state to go back to when full screen ends
    private WindowState _stateBeforeFullScreen = WindowState.Normal;

    // Minimized from full screen: coming back restores full screen
    private bool _minimizedFromFullScreen;

    public FullScreenSupport(Window window, Control bar, ToggleButton pin,
        Func<bool> isFullScreen, Action leftFullScreen)
    {
        _window = window;
        _bar = bar;
        _pin = pin;
        _isFullScreen = isFullScreen;
        _leftFullScreen = leftFullScreen;

        _barIntro.Tick += (_, _) => HideBarAfterIntro();
        window.AddHandler(InputElement.PointerMovedEvent, Window_PointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.PropertyChanged += Window_PropertyChanged;
    }

    public void Show(bool on)
    {
        if (on)
        {
            if (_window.WindowState != WindowState.FullScreen)
                _stateBeforeFullScreen = _window.WindowState;
            _window.WindowState = WindowState.FullScreen;
            // The bar shows for a moment so it can be found again
            _bar.IsVisible = true;
            _barIntro.Stop();
            _barIntro.Start();
        }
        else
        {
            if (_window.WindowState == WindowState.FullScreen)
                _window.WindowState = _stateBeforeFullScreen;
            _barIntro.Stop();
            _bar.IsVisible = false;
        }
    }

    public void Minimize()
    {
        _minimizedFromFullScreen = true;
        _window.WindowState = WindowState.Minimized;
    }

    private void Window_PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property != Window.WindowStateProperty)
            return;
        // Minimizing from full screen passes through Normal on the way down (Windows
        // leaves full screen first), so the state is read once the change has settled
        if (_minimizedFromFullScreen)
        {
            Dispatcher.UIThread.Post(AfterMinimizedStateSettled);
            return;
        }
        if (_window.WindowState != WindowState.FullScreen && _isFullScreen())
            _leftFullScreen();
    }

    private void AfterMinimizedStateSettled()
    {
        if (!_minimizedFromFullScreen || _window.WindowState is WindowState.Minimized or WindowState.FullScreen)
            return;
        _minimizedFromFullScreen = false;
        if (_isFullScreen())
            _window.WindowState = WindowState.FullScreen;
    }

    private void Window_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isFullScreen())
            return;
        var y = e.GetPosition(_window).Y;
        var show = _pin.IsChecked == true || _barIntro.IsEnabled || y < 4
                   || (_bar.IsVisible && y <= _bar.Bounds.Bottom + 8);
        if (show != _bar.IsVisible)
            _bar.IsVisible = show;
    }

    private void HideBarAfterIntro()
    {
        _barIntro.Stop();
        if (_pin.IsChecked != true && !_bar.IsPointerOver)
            _bar.IsVisible = false;
    }
}
