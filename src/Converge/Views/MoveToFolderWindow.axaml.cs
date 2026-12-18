using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Converge.ViewModels;

namespace Converge.Views;

// Visual behaviour only: the filter box has focus when it opens, Down moves from
// the filter into the list, and a double-click on a folder is Move.
public partial class MoveToFolderWindow : Window
{
    public MoveToFolderWindow()
    {
        InitializeComponent();
        FilterBox.AddHandler(KeyDownEvent, FilterBox_KeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        FilterBox.Focus();
    }

    private void FilterBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || Folders.ItemCount == 0)
            return;
        if (Folders.SelectedIndex < 0)
            Folders.SelectedIndex = 0;
        Folders.ContainerFromIndex(Folders.SelectedIndex)?.Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    private void Folders_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MoveToFolderViewModel vm && vm.MoveCommand.CanExecute(null))
            vm.MoveCommand.Execute(null);
    }
}
