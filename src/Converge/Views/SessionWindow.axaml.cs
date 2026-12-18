using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Converge.ViewModels;

namespace Converge.Views;

// A popped-out session's window. Only visual behaviour lives here: the icon, F11,
// the session menu, and the window side of full screen. Every action is a command on
// SessionWindowViewModel or the main window's view model.
public partial class SessionWindow : Window
{
    private FullScreenSupport? _fullScreen;

    private SessionWindowViewModel? ViewModel => DataContext as SessionWindowViewModel;

    public SessionWindow()
    {
        InitializeComponent();
        Icon = Converge.Utilities.AppIcon.Load();
        // F11 is caught on the way down, before a session view sends it to the server
        AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (ViewModel is not { } vm)
            return;

        _fullScreen = new FullScreenSupport(this, FullScreenBar, PinBar,
            () => vm.IsFullScreen, () => vm.IsFullScreen = false);
        // The session menu, anywhere on the strip or the full-screen bar
        foreach (var target in new Control[] { Strip, FullScreenBar })
            target.AddHandler(ContextRequestedEvent, (_, e) =>
            {
                e.Handled = true;
                SessionMenu.Open(target, vm.Session, vm.Main, vm);
            });
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SessionWindowViewModel.IsFullScreen))
                _fullScreen.Show(vm.IsFullScreen);
        };
        // Opened by full screen from a tab
        if (vm.IsFullScreen)
            _fullScreen.Show(true);
    }

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11 && e.KeyModifiers == KeyModifiers.None && ViewModel is { } vm)
        {
            e.Handled = true;
            vm.ToggleFullScreenCommand.Execute(null);
        }
    }

    private void SendKeys_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control button && ViewModel is { } vm)
            SessionMenu.OpenSendKeys(button, vm.Session, vm.Main);
    }

    // Coming back restores full screen
    private void Minimize_Click(object? sender, RoutedEventArgs e) => _fullScreen?.Minimize();
}
