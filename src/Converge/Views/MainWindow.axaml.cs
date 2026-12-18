using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Converge.Models;
using Converge.Sessions;
using Converge.ViewModels;
using System;

namespace Converge.Views
{
    // The main window. Only visual behaviour lives here: the window icon, the pane
    // width tracking, drag gesture detection, mapping double-click to Connect, F11,
    // and the session menu. Every action is a command on
    // MainWindowViewModel.
    public partial class MainWindow : Window
    {
        // Drag drop related fields. The dragged items themselves travel in _draggedItems
        // (the selection, or the one row pressed); the drag data only carries this
        // format so drop targets can recognise a tree drag.
        private static readonly DataFormat<string> TreeItemFormat = DataFormat.CreateStringApplicationFormat("converge-tree-item");
        private IReadOnlyList<ConnectionTreeItem> _draggedItems = [];
        // A plain press on a row that is part of a selection of several keeps the
        // selection, so it can be dragged; released without dragging, that row alone
        // becomes the selection, as a plain click normally does
        private ConnectionTreeItem? _pressedInSelection;
        private Point _dragStartPoint;
        // Avalonia 12 starts a drag from the press event, not a move event
        private PointerPressedEventArgs? _dragPressedArgs;
        private bool _isDragInitiated;

        private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

        public MainWindow()
        {
            InitializeComponent();
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            this.Closing += OnClosing;
            _place = Services.WindowPlacing.Track(this);
            // Where it was last time, set before it shows (appearance.md: Persistence)
            DataContextChanged += (_, _) => Services.WindowPlacing.TryPlace(this, ViewModel?.MainWindowPlace);
        }

        private readonly Func<Converge.Data.WindowPlace> _place;

        protected override async void OnOpened(EventArgs e)
        {
            base.OnOpened(e);

            this.Icon = Converge.Utilities.AppIcon.Load();

            var vm = ViewModel;
            if (vm is null || !await vm.StartAsync())
            {
                // The user backed out of the master password prompt
                Close();
                return;
            }

            // F11 and F1 are caught on the way down, before a session view sends them to the server
            AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);

            ConnectionsTreeView.AddHandler(InputElement.PointerPressedEvent, TreeView_PointerPressed, RoutingStrategies.Tunnel);
            ListPane.AddHandler(InputElement.KeyDownEvent, ListPane_KeyDown, RoutingStrategies.Tunnel);
            ConnectionsTreeView.PointerMoved += TreeView_PointerMoved;
            ConnectionsTreeView.AddHandler(InputElement.PointerReleasedEvent, TreeView_PointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);

            Sessions.AddHandler(PointerPressedEvent, Tabs_PointerPressed, RoutingStrategies.Tunnel);
            Sessions.AddHandler(PointerMovedEvent, Tabs_PointerMoved, RoutingStrategies.Tunnel);
            Sessions.AddHandler(PointerReleasedEvent, Tabs_PointerReleased, RoutingStrategies.Tunnel);
            Sessions.AddHandler(PointerCaptureLostEvent, (_, _) => _draggedTab = null);
            // The session menu on a tab label
            Sessions.AddHandler(ContextRequestedEvent, (_, e) =>
            {
                if (TabSessionAt(e.Source as Visual) is Session session && e.Source is Control target)
                {
                    e.Handled = true;
                    SessionMenu.Open(target, session, vm, null);
                }
            });

            var grid = MainLayoutGrid;
            var leftColumn = grid.ColumnDefinitions[0];
            double lastKnownWidth = -1;

            grid.LayoutUpdated += (_, _) =>
            {
                var currentWidth = leftColumn.ActualWidth;

                if (currentWidth != lastKnownWidth)
                {
                    lastKnownWidth = currentWidth;

                    // Update width tracking
                    if (vm.IsPaneOpen)
                    {
                        vm.LeftPaneWidth = new GridLength(currentWidth);
                        vm.UpdateLastExpandedWidth(currentWidth);
                    }

                    // Show/hide filter row
                    FilterBox.IsVisible = leftColumn.ActualWidth > 120;
                    ClearFilterButton.IsVisible = leftColumn.ActualWidth > 120;
                }
            };
        }

        // Closing waits for the view model: with sessions connected it asks first,
        // then disconnects them. The first close is cancelled while that happens and
        // repeated once it has said yes - posted, so it never runs inside this
        // handler: with nothing connected the answer comes at once, and closing again
        // from inside Closing left the window hidden but not closed, so Converge kept
        // running with no window (2026-10-08).
        private bool _exitConfirmed;

        private void OnClosing(object? sender, WindowClosingEventArgs e)
        {
            if (_exitConfirmed || ViewModel is not { } vm)
                return;

            e.Cancel = true;
            vm.SaveLayout();
            vm.SaveMainWindowPlace(_place());
            Dispatcher.UIThread.Post(async () =>
            {
                if (!await vm.ConfirmExitAsync())
                    return;
                _exitConfirmed = true;
                Close();
            });
        }

        // The main window closing ends Converge, whatever else is still around: a
        // window left open (or hidden) would otherwise keep it running unseen, as
        // Avalonia cancels its own shutdown while any window remains
        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            // Posted: if Avalonia is already shutting down, its loop has ended before
            // this runs, and nothing more happens
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                Dispatcher.UIThread.Post(() => desktop.Shutdown());
        }

        // F11 is always Converge's full screen. F1 is help unless a session has
        // focus, when it goes on to the remote as any other key (2026-10-07).
        private void Window_KeyDown(object? sender, KeyEventArgs e)
        {
            if (ViewModel is not { } vm)
                return;
            // Settings: Ctrl+comma (Cmd on macOS), outside a session - in one, the
            // keys belong to the remote
            var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (e.Key == Key.OemComma && e.KeyModifiers == command && !InSession(e.Source as Visual))
            {
                e.Handled = true;
                vm.OpenSettingsCommand.Execute(null);
                return;
            }
            if (e.KeyModifiers != KeyModifiers.None)
                return;
            if (e.Key == Key.F11)
            {
                e.Handled = true;
                vm.ToggleFullScreenCommand.Execute(null);
            }
            else if (e.Key == Key.F1 && !InSession(e.Source as Visual))
            {
                e.Handled = true;
                vm.HelpCommand.Execute(null);
            }
        }

        private static bool InSession(Visual? focused) =>
            focused?.FindAncestorOfType<SshSessionView>(includeSelf: true) is not null
            || focused?.FindAncestorOfType<RdpSessionView>(includeSelf: true) is not null
            || focused?.FindAncestorOfType<VncSessionView>(includeSelf: true) is not null;

        // Create shortcuts while the list side has focus (the list or the filter box).
        // Caught on the way down, because the tree claims Ctrl+N for itself. Not
        // window-wide: inside a terminal these keys belong to the server (Ctrl+N is
        // bash's next-command). Cmd instead of Ctrl on macOS.
        private void ListPane_KeyDown(object? sender, KeyEventArgs e)
        {
            if (ViewModel is not { } vm || e.Key != Key.N)
                return;

            var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (e.KeyModifiers == command)
            {
                e.Handled = true;
                vm.NewConnectionCommand.Execute(null);
            }
            else if (e.KeyModifiers == (command | KeyModifiers.Shift))
            {
                e.Handled = true;
                vm.CreateFolderCommand.Execute(null);
            }
        }

        private void CloseApplicationMenuItem_Click(object? sender, RoutedEventArgs e)
        {
            this.Close();
        }

        // Event handlers for Cut, Copy, and Paste actions (currently not implemented)
        private void Cut_Click(object? sender, RoutedEventArgs e)
        {
            // TODO: Scafold Cut_Click code
            // This method should handle cutting the selected item(s) from the tree view
        }
        private void Copy_Click(object? sender, RoutedEventArgs e)
        {
            // TODO: Scafold Copy_Click code
            // This method should handle copying the selected item(s) from the tree view
        }
        private void Paste_Click(object? sender, RoutedEventArgs e)
        {
            // TODO: Scafold Paste_Click code
            // This method should handle pasting the cut/copied item(s) into the tree view
        }

        private void TreeView_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            // Any click in the list takes keyboard focus, so the list's keys (Delete,
            // Insert, F2, Ctrl+N) apply to it - otherwise focus can stay in the
            // terminal of an open session and the keys go to the server
            if (!ConnectionsTreeView.IsKeyboardFocusWithin)
                ConnectionsTreeView.Focus(NavigationMethod.Pointer);

            var pressed = FindTreeItem(e.Source as Visual);
            var inSeveral = pressed is not null && ViewModel is { IsSeveralSelected: true } vm && vm.SelectedItems.Contains(pressed);
            _pressedInSelection = null;

            // Right-click selects what is under the pointer, or nothing on empty space,
            // so the right-click menu acts on what was clicked - unless it is part of a
            // selection of several, which the menu then acts on. The menu itself opens
            // on release.
            if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed && ViewModel is not null)
            {
                if (inSeveral)
                    e.Handled = true;
                else
                    ViewModel.SelectedItem = pressed;
                return;
            }

            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                // Plain press inside a selection of several: keep it for dragging
                if (inSeveral && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Meta)) == 0)
                {
                    _pressedInSelection = pressed;
                    e.Handled = true;
                }
                _dragStartPoint = e.GetPosition(sender as Visual);
                _isDragInitiated = true;
                _dragPressedArgs = e;
            }
        }

        // Released without dragging after a plain press inside a selection of
        // several: that row alone becomes the selection
        private void TreeView_PointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            _isDragInitiated = false;
            if (_pressedInSelection is not { } item || e.InitialPressMouseButton != MouseButton.Left)
                return;
            _pressedInSelection = null;
            ConnectionsTreeView.SelectedItems.Clear();
            ConnectionsTreeView.SelectedItem = item;
        }

        // Everything selected goes to the view model, which works out what the
        // single-item commands and Move to Folder apply to
        private void TreeView_SelectionChanged(object? sender, SelectionChangedEventArgs e) =>
            ViewModel?.SetSelection(ConnectionsTreeView.SelectedItems.OfType<ConnectionTreeItem>());

        private async void TreeView_PointerMoved(object? sender, PointerEventArgs e)
        {
            if (!_isDragInitiated) return;

            var position = e.GetPosition(sender as Visual);
            var diff = position - _dragStartPoint;

            if (Math.Abs(diff.X) > 5 || Math.Abs(diff.Y) > 5)
            {
                if (sender is TreeView && e.Source is Control source &&
                    source.DataContext is ConnectionTreeItem item && ViewModel is not null)
                {
                    _pressedInSelection = null;
                    _draggedItems = ViewModel.DragItems(item);
                    var dragData = new DataTransfer();
                    dragData.Add(DataTransferItem.Create(TreeItemFormat, item.Name ?? string.Empty));
                    _isDragInitiated = false;
                    if (_dragPressedArgs is null) return;
                    await DragDrop.DoDragDropAsync(_dragPressedArgs, dragData, DragDropEffects.Move);
                    _isDragInitiated = false;
                    ShowDropRow(null, DropPlace.Into);
                }
            }
        }

        // Hands the drop to the view model. The drop does what the last drag-over
        // showed - the row marked and the place - rather than working it out again
        // from the release point, which can land on the edge between two rows and
        // pick the folder they are in instead (2026-11-05)
        private async void TreeView_Drop(object? sender, DragEventArgs e)
        {
            var (target, place, canDrop) = _shown;
            ShowDropRow(null, DropPlace.Into);
            _shown = default;
            if (!canDrop || !e.DataTransfer.Formats.Contains(TreeItemFormat) || _draggedItems.Count == 0 || ViewModel is null)
                return;

            await ViewModel.MoveAsync(_draggedItems, target, place);
        }

        // What the last drag-over decided, for the drop to carry out
        private (ConnectionTreeItem? Target, DropPlace Place, bool CanDrop) _shown;

        // Shows Move exactly where the view model would accept the drop, and marks
        // the row: a line above it for "just above this folder", a highlight for
        // "into this folder"
        private void TreeView_DragOver(object? sender, DragEventArgs e)
        {
            var (target, row, topOfRow) = DropTargetAt(e);
            var canDrop = e.DataTransfer.Formats.Contains(TreeItemFormat)
                          && MainWindowViewModel.CanDrop(_draggedItems, target);
            var place = MainWindowViewModel.PlaceFor(_draggedItems, target, topOfRow);

            _shown = (target, place, canDrop);
            ShowDropRow(canDrop && target?.FolderId is not null ? row : null, place);
            e.DragEffects = canDrop ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        }

        private void TreeView_DragLeave(object? sender, DragEventArgs e)
        {
            _shown = default;
            ShowDropRow(null, DropPlace.Into);
        }

        private TreeViewItem? _dropRow;

        private void ShowDropRow(TreeViewItem? row, DropPlace place)
        {
            if (_dropRow is not null && (!ReferenceEquals(_dropRow, row) || row is null))
            {
                _dropRow.Classes.Remove("dropInto");
                _dropRow.Classes.Remove("dropBefore");
            }
            _dropRow = row;
            if (row is null)
                return;
            row.Classes.Set("dropBefore", place == DropPlace.Before);
            row.Classes.Set("dropInto", place == DropPlace.Into);
        }

        // The item under the pointer during a drag, its row, and whether the pointer
        // is in the top third of that row's own line (not its children)
        private (ConnectionTreeItem? Item, TreeViewItem? Row, bool TopOfRow) DropTargetAt(DragEventArgs e)
        {
            var hit = this.InputHitTest(e.GetPosition(this)) as Visual;
            Control? line = null;
            TreeViewItem? row = null;
            for (var visual = hit; visual is not null; visual = visual.GetVisualParent())
            {
                if (line is null && visual is Control { Name: "PART_LayoutRoot" } part)
                    line = part;
                if (visual is TreeViewItem item)
                {
                    row = item;
                    break;
                }
            }
            var top = line is not null && e.GetPosition(line).Y < line.Bounds.Height / 3;
            return (FindTreeItem(hit), row, top);
        }

        // The tree item under a visual: walk up from the hit control to the first one
        // whose DataContext is a ConnectionTreeItem (the TreeViewItem row counts, so
        // padding and the space after the name are included).

        private static ConnectionTreeItem? FindTreeItem(Visual? visual)
        {
            for (; visual is not null; visual = visual.GetVisualParent())
            {
                if (visual is Control { DataContext: ConnectionTreeItem item })
                    return item;
            }
            return null;
        }

        // Tab strip: dragging a tab along the strip reorders it.
        // A tab being dragged; null when no left press is on a tab.
        private Session? _draggedTab;
        private Point _tabPressPoint;
        private bool _isTabDragging;

        private void Tabs_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            _draggedTab = null;
            _isTabDragging = false;
            if (e.GetCurrentPoint(Sessions).Properties.IsLeftButtonPressed &&
                TabSessionAt(e.Source as Visual) is Session session)
            {
                _draggedTab = session;
                _tabPressPoint = e.GetPosition(Sessions);
            }
        }

        private void Tabs_PointerMoved(object? sender, PointerEventArgs e)
        {
            if (_draggedTab is null || ViewModel is null)
                return;

            var position = e.GetPosition(Sessions);
            if (!_isTabDragging)
            {
                if (Math.Abs(position.X - _tabPressPoint.X) < 6)
                    return;
                // Captured by the strip, not the tab: the tab's own container is
                // rebuilt each time it moves
                _isTabDragging = true;
                e.Pointer.Capture(Sessions);
            }

            // The new place is after every other tab whose middle is left of the
            // pointer. Moving a tab shifts the others away from the pointer, so this
            // does not flick back and forth between tabs of different widths.
            var index = 0;
            for (var i = 0; i < Sessions.ItemCount; i++)
            {
                if (Sessions.ContainerFromIndex(i) is not TabItem tab ||
                    ReferenceEquals(tab.DataContext, _draggedTab) ||
                    tab.TranslatePoint(new Point(tab.Bounds.Width / 2, 0), Sessions) is not Point middle)
                    continue;
                if (middle.X < position.X)
                    index++;
            }
            ViewModel.MoveSession(_draggedTab, index);
            e.Handled = true;
        }

        private void Tabs_PointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (_isTabDragging)
            {
                e.Pointer.Capture(null);
                e.Handled = true;
            }
            _draggedTab = null;
            _isTabDragging = false;
        }

        // The session whose tab label holds this visual; null for the tab's buttons
        // and for anything outside the tab labels (the session view included).
        private static Session? TabSessionAt(Visual? visual)
        {
            for (; visual is not null; visual = visual.GetVisualParent())
            {
                if (visual is Button)
                    return null;
                if (visual is TabItem { DataContext: Session session })
                    return session;
            }
            return null;
        }

        // Double-click on a connection connects to it
        private void ConnectionsTreeView_DoubleTapped(object? sender, RoutedEventArgs e)
        {
            if (ViewModel?.ConnectCommand.CanExecute(null) == true)
                ViewModel.ConnectCommand.Execute(null);
        }
    }
}
