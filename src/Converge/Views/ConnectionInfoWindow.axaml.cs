using System;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Converge.ViewModels;

namespace Converge.Views;

// The connection information window. Visual behaviour only: the once-a-second
// refresh, and putting the copy text on the clipboard.
public partial class ConnectionInfoWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public ConnectionInfoWindow()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => (DataContext as ConnectionInfoViewModel)?.Refresh();
        Opened += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ConnectionInfoViewModel info || Clipboard is not { } clipboard)
            return;
        await clipboard.SetTextAsync(info.CopyText());
        // Say it happened (interface rules: always report the outcome)
        CopyButton.Content = "Copied";
        DispatcherTimer.RunOnce(() => CopyButton.Content = "Copy", TimeSpan.FromSeconds(2));
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
