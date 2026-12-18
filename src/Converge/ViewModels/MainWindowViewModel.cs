using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Converge.Data;
using Converge.Models;
using Converge.Services;
using Converge.Sessions;
using Converge.Utilities;
using Converge.Data.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Converge.ViewModels
{
    // The main window's state and every action it offers. The work itself is done by
    // the services; anything that needs the user goes through IDialogService. The menu
    // and toolbar bind to the same commands, so they always agree.
    public partial class MainWindowViewModel : ObservableObject, ISessionCommands
    {
        private const double CollapsedPaneWidth = 42;

        private readonly ConnectionService _connections;
        private readonly SettingsService _settings;
        private readonly VaultStore _vault;
        private readonly IDialogService _dialogs;
        private readonly ISessionWindows _windows;
        private readonly ILinkOpener _links;
        private readonly ILogSettings _log;
        private readonly IKeyboardSettings _keyboard;
        private readonly IAppLifetime _lifetime;
        private readonly IWindowPlaces _places;
        private readonly BackupService _backup;
        private readonly ImportService _import;
        private readonly RdmImportService _rdmImport;

        public const string HelpUrl = "https://evilgeniuslabs.ca/books/converge-help";
        private bool _started;

        // Indicates if the left pane is open
        [ObservableProperty]
        private bool isPaneOpen = true;

        // Currently selected item in the tree
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(EditConnectionCommand))]
        [NotifyCanExecuteChangedFor(nameof(DeleteConnectionCommand))]
        [NotifyCanExecuteChangedFor(nameof(DuplicateConnectionCommand))]
        [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
        [NotifyCanExecuteChangedFor(nameof(DeleteFolderCommand))]
        [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
        [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
        [NotifyCanExecuteChangedFor(nameof(DisconnectSelectedCommand))]
        [NotifyPropertyChangedFor(nameof(IsConnectionSelected))]
        [NotifyPropertyChangedFor(nameof(IsFolderSelected))]
        [NotifyPropertyChangedFor(nameof(IsNothingSelected))]
        [NotifyPropertyChangedFor(nameof(CanCreateHere))]
        [NotifyCanExecuteChangedFor(nameof(MoveToFolderCommand))]
        private ConnectionTreeItem? selectedItem;

        // What the last action did, shown in the status bar
        [ObservableProperty]
        private string statusMessage = string.Empty;

        // Text typed in the filter box; the tree shows only matching connections
        [ObservableProperty]
        private string filterText = string.Empty;

        // The whole tree as last loaded, so filtering does not go back to the database
        private ConnectionTree? _tree;

        // Open folders as the user left them, kept aside while a filter opens every folder
        private readonly HashSet<int> _expandedFolders = new();
        private bool _showingFilter;

        // Stores the last expanded width of the left pane for restoration
        private double _lastExpandedWidth = 250;

        // The width of the left pane (binds to the UI)
        [ObservableProperty]
        private GridLength leftPaneWidth = new GridLength(250);

        // The window title, with the version from the assembly
        public string WindowTitle => $"Converge {AppInfo.Version}";

        // The open sessions, shown as tabs, and the one in front
        public SessionManager SessionManager { get; }

        // Collection representing the items in the connection/folder tree
        public ObservableCollection<ConnectionTreeItem> ConnectionTreeItems { get; } = new();

        public MainWindowViewModel(
            ConnectionService connections,
            SettingsService settings,
            VaultStore vault,
            IDialogService dialogs,
            SessionManager sessionManager,
            ILinkOpener links,
            BackupService backup,
            ImportService import,
            RdmImportService rdmImport,
            ILogSettings log,
            ISessionWindows windows,
            IAppLifetime lifetime,
            IWindowPlaces places,
            IKeyboardSettings keyboard)
        {
            _log = log;
            _keyboard = keyboard;
            _keyboard.SystemKeysUnavailable += message => _ = ShowSystemKeysNoticeAsync(message);
            _lifetime = lifetime;
            _places = places;
            _windows = windows;
            _backup = backup;
            _import = import;
            _rdmImport = rdmImport;
            _links = links;
            _connections = connections;
            _settings = settings;
            _vault = vault;
            _dialogs = dialogs;
            SessionManager = sessionManager;

            // Session commands follow the sessions: Disconnect is only available while
            // there is a session to disconnect
            // The status bar follows the tab in front: bringing a tab forward, or the
            // one in front changing state, says where that session stands, so the
            // bar never goes on reporting an older session's success
            SessionManager.PropertyChanged += (_, e) =>
            {
                RefreshSessionCommands();
                if (e.PropertyName == nameof(SessionManager.ActiveSession))
                    ReportFrontSession();
            };
            SessionManager.Sessions.CollectionChanged += (_, e) =>
            {
                foreach (Session session in e.NewItems ?? Array.Empty<Session>())
                    session.PropertyChanged += (sender, args) =>
                    {
                        RefreshSessionCommands();
                        if (args.PropertyName == nameof(Session.State) && ReferenceEquals(sender, SessionManager.ActiveSession))
                            ReportFrontSession();
                    };
                RefreshSessionCommands();
            };
            // A connection opens the way it was last shown (appearance.md:
            // Persistence)
            SessionManager.Opened += RestoreView;
            // A popped-out session that leaves - closed, ended by the server, or
            // docked - takes its window with it
            SessionManager.PoppedOut.CollectionChanged += (_, e) =>
            {
                foreach (Session session in e.OldItems ?? Array.Empty<Session>())
                    _windows.Close(session);
                RefreshSessionCommands();
            };
        }

        private void RefreshSessionCommands()
        {
            DisconnectCommand.NotifyCanExecuteChanged();
            DisconnectSelectedCommand.NotifyCanExecuteChanged();
        }

        // Single-item commands (Edit, Rename, Delete, Connect) act on one item, so
        // they are off while several are selected
        private Connection? SelectedConnection => IsSeveralSelected ? null : SelectedItem?.Connection;
        private int? SelectedFolderId => !IsSeveralSelected && SelectedItem is { Connection: null, FolderId: int id } ? id : null;
        private bool HasSelectedConnection => SelectedConnection is not null;
        private bool HasSelectedFolder => SelectedFolderId is not null;
        private bool HasSelectedConnectionOrFolder => HasSelectedConnection || HasSelectedFolder;

        // What the selection is, so the tree's right-click menu shows the entries that
        // fit.
        public bool IsConnectionSelected => HasSelectedConnection;
        public bool IsFolderSelected => HasSelectedFolder;
        public bool IsNothingSelected => SelectedItems.Count == 0;
        public bool IsSeveralSelected => _several.Count > 1;
        // New Connection and Create Folder go into the selected folder, or the top
        // level when nothing is selected
        public bool CanCreateHere => !IsConnectionSelected && !IsSeveralSelected;

        // Several items selected in the tree (Ctrl+click, Shift+click), from the view;
        // empty when one or none is, and SelectedItem is the selection
        private IReadOnlyList<ConnectionTreeItem> _several = [];

        // Every selected connection and folder, in the order they are shown in the
        // tree
        public IReadOnlyList<ConnectionTreeItem> SelectedItems =>
            IsSeveralSelected
                ? InTreeOrder(_several)
                : SelectedItem is { } item && (item.Connection is not null || item.FolderId is not null) ? [item] : [];

        // The tree's selection changed: the view passes everything selected
        public void SetSelection(IEnumerable<ConnectionTreeItem> items)
        {
            var list = items.Where(i => i.Connection is not null || i.FolderId is not null).ToList();
            _several = list.Count > 1 ? list : [];
            OnPropertyChanged(nameof(IsSeveralSelected));
            OnPropertyChanged(nameof(IsConnectionSelected));
            OnPropertyChanged(nameof(IsFolderSelected));
            OnPropertyChanged(nameof(IsNothingSelected));
            OnPropertyChanged(nameof(CanCreateHere));
            EditConnectionCommand.NotifyCanExecuteChanged();
            DeleteConnectionCommand.NotifyCanExecuteChanged();
            DuplicateConnectionCommand.NotifyCanExecuteChanged();
            ConnectCommand.NotifyCanExecuteChanged();
            DeleteFolderCommand.NotifyCanExecuteChanged();
            RenameCommand.NotifyCanExecuteChanged();
            DeleteSelectedCommand.NotifyCanExecuteChanged();
            DisconnectSelectedCommand.NotifyCanExecuteChanged();
            MoveToFolderCommand.NotifyCanExecuteChanged();
        }

        private List<ConnectionTreeItem> InTreeOrder(IEnumerable<ConnectionTreeItem> items)
        {
            var position = new Dictionary<ConnectionTreeItem, int>();
            void Number(IEnumerable<ConnectionTreeItem> level)
            {
                foreach (var item in level)
                {
                    position[item] = position.Count;
                    Number(item.Children);
                }
            }
            Number(ConnectionTreeItems);
            return items.OrderBy(i => position.GetValueOrDefault(i, int.MaxValue)).ToList();
        }

        // Startup: create or unlock the vault (which opens the encrypted database and
        // brings it up to date), restore the layout, load the tree. False means the user backed out of the password
        // prompt and the application should close.
        public async Task<bool> StartAsync()
        {
            if (!_vault.Exists())
            {
                var password = await _dialogs.CreateMasterPasswordAsync();
                if (string.IsNullOrWhiteSpace(password))
                    return false;
                _vault.Create(password);
                // The first step's outcome (interface rules: always report the outcome)
                StatusMessage = "Master password set. Everything Converge saves is encrypted with it.";
            }
            else if (!await _dialogs.UnlockVaultAsync())
            {
                return false;
            }

            if (double.TryParse(_settings.Get(SettingsService.LastPaneWidth), NumberStyles.Float, CultureInfo.InvariantCulture, out var storedWidth)
                && storedWidth > CollapsedPaneWidth)
            {
                LeftPaneWidth = new GridLength(storedWidth);
            }

            // The folders open last time (appearance.md: Persistence)
            _expandedFolders.Clear();
            foreach (var id in (_settings.Get(SettingsService.OpenFolders) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var folderId))
                    _expandedFolders.Add(folderId);
            _foldersRestored = true;

            await ReloadTreeAsync();
            _started = true;
            await OfferToReopenAsync();
            return true;
        }

        // The sessions open when Converge last closed: offered once, then forgotten
        // until the next close records them again (appearance.md: Persistence)
        private async Task OfferToReopenAsync()
        {
            var ids = ParseIds(_settings.Get(SettingsService.OpenSessions));
            _settings.Set(SettingsService.OpenSessions, "");
            var all = _tree?.AllConnections.ToDictionary(c => c.Id) ?? [];
            var connections = ids.Where(all.ContainsKey).Select(id => all[id]).ToList();
            if (connections.Count == 0)
                return;
            var names = string.Join(", ", connections.Select(c => c.Name));
            var those = connections.Count == 1 ? "This session was" : "These sessions were";
            if (!await _dialogs.ConfirmAsync($"{those} open when Converge last closed: {names}.\n\nReopen {(connections.Count == 1 ? "it" : "them")}?"))
                return;
            // Each opens the way it was last shown; they connect side by side
            foreach (var connection in connections)
                _ = ReopenAsync(connection);
        }

        private async Task ReopenAsync(Connection connection)
        {
            var session = await SessionManager.OpenAsync(connection);
            ReportConnectResult(session);
        }

        private static List<int> ParseIds(string? text) =>
            (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(id => int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0)
                .Where(id => id > 0).ToList();

        // The open folders came from the last run, not from the list on screen (which
        // is still empty) - the first fill of the list uses them as they are
        private bool _foldersRestored;

        // Saves the pane width and the open folders for next time. Nothing to save if
        // startup never finished.
        public void SaveLayout()
        {
            if (!_started)
                return;
            _settings.Set(SettingsService.LastPaneWidth, LeftPaneWidth.Value.ToString(CultureInfo.InvariantCulture));
            if (!_showingFilter)
            {
                _expandedFolders.Clear();
                CollectExpandedFolders(ConnectionTreeItems, _expandedFolders);
            }
            _settings.Set(SettingsService.OpenFolders, string.Join(",", _expandedFolders.Order().Select(id => id.ToString(CultureInfo.InvariantCulture))));
        }

        // The main window's place, kept between runs in converge.config
        public WindowPlace? MainWindowPlace => _places.MainWindow;

        public void SaveMainWindowPlace(WindowPlace place) => _places.SaveMainWindow(place);

        // How a connection's session was last shown (Connection.LastView)
        public const string WindowView = "Window", FullScreenView = "FullScreen";

        // A new session opens the way its connection was last shown: in its own
        // window, or full screen; a tab otherwise
        private void RestoreView(Session session)
        {
            switch (session.Connection.LastView)
            {
                case WindowView:
                    PopOut(session);
                    break;
                case FullScreenView:
                    ToggleFullScreen(session);
                    break;
            }
        }

        // Remembered as it changes, so it holds however the session is closed
        public void RememberView(Session session, string? view)
        {
            if (session.Connection.LastView == view)
                return;
            session.Connection.LastView = view;
            _ = SaveAsync(() => _connections.SetLastViewAsync(session.Connection.Id, view));
        }

        // A popped-out window closed: where it was, for next time
        public void RememberWindowPlace(Session session, WindowPlace place)
        {
            var c = session.Connection;
            (c.WindowX, c.WindowY, c.WindowWidth, c.WindowHeight) = (place.X, place.Y, place.Width, place.Height);
            _ = SaveAsync(() => _connections.SetWindowPlaceAsync(c.Id, place.X, place.Y, place.Width, place.Height));
        }

        // A failure to remember is not worth interrupting anyone for
        private static async Task SaveAsync(Func<Task> save)
        {
            try
            {
                await save();
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Could not save how a session was shown");
            }
        }

        // Rebuilds the tree from the connection service, keeping open folders open.
        // Open sessions take the saved settings too, for their next connect.
        public async Task ReloadTreeAsync()
        {
            _tree = await _connections.GetTreeAsync();
            SessionManager.Refresh(_tree.AllConnections);
            ShowTree();
        }

        partial void OnFilterTextChanged(string value) => ShowTree();

        [RelayCommand]
        private void ClearFilter() => FilterText = string.Empty;

        // Fills the tree from the loaded copy, applying the filter. While filtering,
        // every folder on the way to a match is open; clearing the filter puts the
        // folders back the way the user had them.
        private void ShowTree()
        {
            if (_tree is null)
                return;

            if (!_showingFilter && !_foldersRestored)
            {
                _expandedFolders.Clear();
                CollectExpandedFolders(ConnectionTreeItems, _expandedFolders);
            }
            _foldersRestored = false;

            _showingFilter = !string.IsNullOrWhiteSpace(FilterText);
            var tree = _tree.Filter(FilterText);

            ConnectionTreeItems.Clear();
            foreach (var folder in tree.Folders)
                ConnectionTreeItems.Add(ToItem(folder, _showingFilter ? null : _expandedFolders));
            foreach (var connection in tree.RootConnections)
                ConnectionTreeItems.Add(ToItem(connection));

            // Nothing to show: the list pane says why, in words rather than a row
            EmptyListText = _tree.IsEmpty
                ? "No connections yet. Use New to add one."
                : tree.IsEmpty
                    ? $"No connections match '{FilterText.Trim()}'."
                    : string.Empty;
            HasNoConnections = _tree.IsEmpty;
        }

        // Shown in the list pane when it has nothing to show: no connections at all,
        // or none matching the filter. Empty while the list has rows.
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsListEmpty))]
        private string emptyListText = string.Empty;

        public bool IsListEmpty => EmptyListText.Length > 0;

        // No connections saved at all, so the session area cannot ask for a
        // double-click on one
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SessionAreaHint))]
        private bool hasNoConnections;

        // The session area with no session open
        public string SessionAreaHint => HasNoConnections
            ? "Add a connection with New, then double-click it in the list to open it."
            : "Double-click a connection to open it.";

        private static void CollectExpandedFolders(IEnumerable<ConnectionTreeItem> items, HashSet<int> expanded)
        {
            foreach (var item in items)
            {
                if (item.IsExpanded && item.FolderId is int id)
                    expanded.Add(id);
                CollectExpandedFolders(item.Children, expanded);
            }
        }

        // expanded null means open every folder
        private static ConnectionTreeItem ToItem(FolderNode node, HashSet<int>? expanded)
        {
            var item = new ConnectionTreeItem
            {
                Name = node.Folder.Name,
                FolderId = node.Folder.Id,
                Folder = node.Folder,
                IsExpanded = expanded?.Contains(node.Folder.Id) ?? true
            };
            foreach (var child in node.Folders)
                item.Children.Add(ToItem(child, expanded));
            foreach (var connection in node.Connections)
                item.Children.Add(ToItem(connection));
            return item;
        }

        private static ConnectionTreeItem ToItem(Connection connection) =>
            new() { Name = connection.Name, Connection = connection };

        // New connections go into the selected folder, or the root
        [RelayCommand]
        private async Task NewConnection()
        {
            var result = await _dialogs.EditConnectionAsync(null);
            if (result is null)
                return;

            result.FolderId = SelectedFolderId;
            await _connections.AddConnectionAsync(result);
            await ReloadTreeAsync();
            StatusMessage = $"Added connection '{result.Name}'.";
        }

        [RelayCommand(CanExecute = nameof(HasSelectedConnection))]
        private async Task EditConnection()
        {
            if (SelectedConnection is Connection selected)
                await EditAsync(selected);
        }

        // The session menu's Edit Connection: the connection this session was opened
        // from. Saving reaches the open session at once (SessionManager.Refresh).
        [RelayCommand]
        private Task EditSessionConnection(Session session) => EditAsync(session.Connection);

        // The gauge on the tab and the session menu's Connection Information: how the
        // session's picture is streaming (Decisions.md: Connection information window)
        [RelayCommand]
        private void ShowConnectionInfo(Session session)
        {
            if (session is IMeasuredStream stream)
                _windows.ShowConnectionInfo(new ConnectionInfoViewModel(session, stream));
        }

        private async Task EditAsync(Connection selected)
        {
            // As saved now: a session may have changed it since the list was loaded
            var original = await _connections.GetConnectionAsync(selected.Id) ?? selected;

            var result = await _dialogs.EditConnectionAsync(original);
            if (result is null)
                return;

            result.Id = original.Id;
            await _connections.UpdateConnectionAsync(result);
            await ReloadTreeAsync();
            StatusMessage = $"Saved connection '{result.Name}'.";
        }

        // Opens the editor on a copy of the selected connection; saving adds it at the
        // end of the same folder, Cancel adds nothing.
        [RelayCommand(CanExecute = nameof(HasSelectedConnection))]
        private async Task DuplicateConnection()
        {
            if (SelectedConnection is not Connection selected)
                return;
            var original = await _connections.GetConnectionAsync(selected.Id) ?? selected;

            var result = await _dialogs.EditConnectionAsync(ConnectionService.DuplicateOf(original));
            if (result is null)
                return;

            result.FolderId = original.FolderId;
            await _connections.AddConnectionAsync(result);
            await ReloadTreeAsync();
            StatusMessage = $"Added connection '{result.Name}', a copy of '{original.Name}'.";
        }

        [RelayCommand(CanExecute = nameof(HasSelectedConnection))]
        private async Task DeleteConnection()
        {
            if (SelectedConnection is not Connection connection)
                return;

            if (!await _dialogs.ConfirmAsync(
                    $"Delete the connection '{connection.Name}'?\n\nThis cannot be undone.",
                    new ConfirmButtons("Delete Connection", "Delete", Destructive: true)))
                return;

            await _connections.DeleteConnectionAsync(connection.Id);
            await ReloadTreeAsync();
            StatusMessage = $"Deleted connection '{connection.Name}'.";
        }

        // Opens a session for the selected connection in a tab, or switches to its
        // tab if it is already open. Double-click does the same. Another connect may
        // start while one is still trying: by default the command stays disabled
        // until the first finishes, so a host that does not answer held up every
        // other connect until it timed out, even after its tab was closed
        // (2026-10-08).
        [RelayCommand(CanExecute = nameof(HasSelectedConnection), AllowConcurrentExecutions = true)]
        private async Task Connect()
        {
            if (SelectedConnection is not Connection connection)
                return;

            StatusMessage = $"Connecting to '{connection.Name}'...";
            var session = await SessionManager.OpenAsync(connection);
            if (SessionManager.IsPoppedOut(session))
                _windows.Activate(session);
            ReportConnectResult(session);
        }

        private bool HasActiveSession => SessionManager.ActiveSession is not null;

        // Disconnect ends the session and closes its tab or window: a user who
        // disconnects is done with it, and a double-click on the connection opens it
        // again (Decisions.md: Disconnect closes the tab). Only a session that ended
        // on its own - dropped or failed - keeps its tab, with Reconnect.
        [RelayCommand(CanExecute = nameof(HasActiveSession))]
        private async Task Disconnect()
        {
            if (SessionManager.ActiveSession is Session session)
                await CloseSession(session);
        }

        private bool SelectedConnectionOpen =>
            SelectedConnection is Connection c && SessionManager.FindAllOpen(c.Id).Count > 0;

        // Right-click Disconnect on a connection in the list: all its sessions
        [RelayCommand(CanExecute = nameof(SelectedConnectionOpen))]
        private async Task DisconnectSelected()
        {
            if (SelectedConnection is not Connection c)
                return;
            // SSH can have several
            foreach (var session in SessionManager.FindAllOpen(c.Id))
                await CloseSession(session);
        }

        // The Reconnect button on a disconnected or failed session
        [RelayCommand(AllowConcurrentExecutions = true)]
        private async Task Reconnect(Session session)
        {
            StatusMessage = $"Connecting to '{session.Title}'...";
            await session.ConnectAsync();
            ReportConnectResult(session);
        }

        // F11, the tab's menu, or its button: full screen for the given session (or
        // the one in front). The session pops out into a window of its own that fills
        // the screen, so the main window stays a normal window behind it; leaving
        // full screen puts the session back in its tab (Decisions.md: Full screen).
        [RelayCommand]
        private void ToggleFullScreen(Session? session)
        {
            session ??= SessionManager.ActiveSession;
            if (session is null || !SessionManager.Sessions.Contains(session))
                return;
            SessionManager.PopOut(session);
            _windows.Open(new SessionWindowViewModel(session, this) { IsFullScreen = true, DockWhenFullScreenEnds = true });
            RememberView(session, FullScreenView);
        }

        // The tab's close button and Disconnect on the session menu: that session,
        // which need not be the one in front, is disconnected and its tab or window
        // closed
        [RelayCommand]
        private async Task CloseSession(Session session)
        {
            await SessionManager.CloseAsync(session);
            StatusMessage = $"Disconnected from '{session.Title}'.";
        }

        // The tab's Pop Out: the session moves into a window of its own and keeps
        // running
        [RelayCommand]
        private void PopOut(Session session)
        {
            if (!SessionManager.Sessions.Contains(session))
                return;
            SessionManager.PopOut(session);
            _windows.Open(new SessionWindowViewModel(session, this));
            RememberView(session, WindowView);
            StatusMessage = $"'{session.Title}' is in its own window.";
        }

        // A popped-out window's Dock: the session goes back into a tab, in front,
        // and its window closes
        [RelayCommand]
        private void Dock(Session session)
        {
            if (!SessionManager.IsPoppedOut(session))
                return;
            SessionManager.Dock(session);
            RememberView(session, null);
            StatusMessage = $"'{session.Title}' is back in a tab.";
        }

        // The session menu's Save Copied Files: files copied on the remote desktop are
        // saved into a folder the user picks (Decisions.md: Remote clipboard, files
        // from the remote - the way on Linux and macOS, and on Windows too)
        [RelayCommand]
        private async Task SaveCopiedFiles(Session session)
        {
            if (session is not IRemoteFiles remote || remote.CopiedFiles is not { } list)
                return;
            var folder = await _dialogs.PickFolderAsync("Save Copied Files", null);
            if (folder is null)
                return;
            var total = list.TotalSize;
            var progress = new Progress<long>(bytes => StatusMessage = total > 0
                ? $"Saving files from '{session.Title}': {bytes * 100 / total}%"
                : $"Saving files from '{session.Title}': {bytes / (1024 * 1024)} MB");
            try
            {
                var count = await RemoteFileSaver.SaveAsync(list, folder, progress, CancellationToken.None);
                StatusMessage = $"Saved {count} {(count == 1 ? "file" : "files")} from '{session.Title}' to {folder}.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Saving files from '{session.Title}' failed: {ex.Message}";
            }
        }

        // The session menu's Send Keys: RDP and VNC send the combination at once
        public void SendKeys(Session session, KeyCombination keys)
        {
            if (session is not ISendsKeys sender || !session.IsConnected)
                return;
            sender.SendKeys(keys);
            StatusMessage = $"Sent {KeyCombinations.Label(keys)} to '{session.Title}'.";
        }

        // Dragging a tab along the tab strip
        public void MoveSession(Session session, int index) => SessionManager.Move(session, index);

        // Where the session in front stands. With no tab left, whatever closed the
        // last one reports it.
        private void ReportFrontSession()
        {
            if (SessionManager.ActiveSession is not Session session)
                return;
            StatusMessage = session.State switch
            {
                SessionState.Connected => $"Connected to '{session.Title}'.",
                SessionState.New or SessionState.Connecting => $"Connecting to '{session.Title}'...",
                SessionState.Failed when session.Error.Length > 0 => $"'{session.Title}' is not connected: {session.Error}",
                _ => $"'{session.Title}' is not connected."
            };
        }

        private void ReportConnectResult(Session session) =>
            StatusMessage = session.Cancelled
                ? $"Connection to '{session.Title}' cancelled."
                : session.State == SessionState.Failed
                    ? $"Could not connect to '{session.Title}': {session.Error}"
                    : $"Connected to '{session.Title}'.";

        // Closing Converge with sessions still connected asks first, then
        // disconnects them all. False means stay open.
        public async Task<bool> ConfirmExitAsync()
        {
            var live = SessionManager.All.Count(s => s.IsConnected || s.IsBusy);
            if (live > 0)
            {
                var message = live == 1
                    ? "1 session is still connected. Disconnect it and close Converge?"
                    : $"{live} sessions are still connected. Disconnect them and close Converge?";
                if (!await _dialogs.ConfirmAsync(message))
                    return false;
            }

            // Remembered before they close, to offer at the next start: the sessions
            // still connected or connecting, in tab order then popped out
            if (_started)
                _settings.Set(SettingsService.OpenSessions, string.Join(",",
                    SessionManager.All.Where(s => s.IsConnected || s.IsBusy).Select(s => s.Connection.Id.ToString(CultureInfo.InvariantCulture))));
            await SessionManager.CloseAllAsync();
            return true;
        }

        // New folder inside the selected folder, or at the root
        [RelayCommand]
        private async Task CreateFolder()
        {
            // Says where the folder will go before it is made
            var where = SelectedFolderId is not null && SelectedItem is { } parent
                ? $"inside '{parent.Name}'"
                : "at the top level";
            var name = await _dialogs.PromptAsync("Create Folder", $"Name of the new folder, {where}:");
            if (string.IsNullOrWhiteSpace(name))
                return;

            try
            {
                await _connections.CreateFolderAsync(name, SelectedFolderId);
                await ReloadTreeAsync();
                StatusMessage = $"Created folder '{name.Trim()}'.";
            }
            catch (Exception ex)
            {
                Serilog.Log.Error(ex, "Creating a folder failed");
                await _dialogs.ShowMessageAsync(
                    $"The folder '{name.Trim()}' could not be created.\n\nTry again. If it keeps failing, {Lower(FileProblems.SeeLog)}",
                    "Create Folder");
            }
        }

        // Deletes the selected folder and, after confirmation, everything inside it
        [RelayCommand(CanExecute = nameof(HasSelectedFolder))]
        private async Task DeleteFolder()
        {
            if (SelectedItem is not { Connection: null, FolderId: int folderId } folder)
                return;

            var contents = await _connections.CountFolderContentsAsync(folderId);
            if (!await _dialogs.ConfirmAsync(DeleteFolderQuestion(folder.Name, contents),
                    new ConfirmButtons("Delete Folder", "Delete", Destructive: true)))
                return;

            await _connections.DeleteFolderAsync(folderId);
            await ReloadTreeAsync();
            StatusMessage = $"Deleted folder '{folder.Name}'.";
        }

        // Says what goes with the folder, connections and folders counted apart, and
        // that there is no way back
        public static string DeleteFolderQuestion(string name, FolderContents contents)
        {
            var parts = new List<string>();
            if (contents.Connections > 0)
                parts.Add(Count(contents.Connections, "connection"));
            if (contents.Folders > 0)
                parts.Add(Count(contents.Folders, "folder"));
            var question = contents.IsEmpty
                ? $"Delete the folder '{name}'? It is empty."
                : $"Delete the folder '{name}' and the {string.Join(" and ", parts)} in it?";
            return question + "\n\nThis cannot be undone.";
        }

        // The Delete key in the list: deletes the selected connection or folder, each
        // with its usual confirmation.
        [RelayCommand(CanExecute = nameof(HasSelectedConnectionOrFolder))]
        private Task DeleteSelected() =>
            HasSelectedConnection ? DeleteConnectionCommand.ExecuteAsync(null)
            : HasSelectedFolder ? DeleteFolderCommand.ExecuteAsync(null)
            : Task.CompletedTask;

        // Renames the selected connection or folder. F2 does the same.
        [RelayCommand(CanExecute = nameof(HasSelectedConnectionOrFolder))]
        private async Task Rename()
        {
            if (SelectedItem is not ConnectionTreeItem item || !HasSelectedConnectionOrFolder)
                return;

            var kind = item.Connection is null ? "Folder" : "Connection";
            var name = await _dialogs.PromptAsync($"Rename {kind}", "Enter the new name:", item.Name);
            if (string.IsNullOrWhiteSpace(name) || name == item.Name)
                return;

            if (item.Connection is Connection connection)
                await _connections.RenameConnectionAsync(connection.Id, name);
            else if (item.FolderId is int folderId)
                await _connections.RenameFolderAsync(folderId, name);

            await ReloadTreeAsync();
            StatusMessage = $"Renamed {kind.ToLowerInvariant()} '{item.Name}' to '{name}'.";
        }

        // Help --> About and the EG mark in the toolbar
        [RelayCommand]
        private Task About() => _dialogs.ShowAboutAsync();

        // Help --> Help: the Converge help book on evilgeniuslabs.ca
        [RelayCommand]
        private Task Help() => _links.OpenAsync(HelpUrl);

        // Edit --> Settings (Ctrl+comma): Converge's own settings (appearance.md: The
        // Settings window). The log level moved here from the Help menu.
        [RelayCommand]
        private async Task OpenSettings()
        {
            var current = new AppSettings(_log.Level, _log.DaysKept, _keyboard.CommandKey, _keyboard.ShowSystemKeysNotice);
            if (await _dialogs.EditSettingsAsync(current) is not { } chosen)
                return;

            if (chosen.CommandKey != current.CommandKey)
                _keyboard.SetCommandKey(chosen.CommandKey);
            if (chosen.ShowSystemKeysNotice != current.ShowSystemKeysNotice)
                _keyboard.SetShowSystemKeysNotice(chosen.ShowSystemKeysNotice);

            var restartNeeded = chosen.LogDaysKept != current.LogDaysKept && _log.SetDaysKept(chosen.LogDaysKept);
            if (chosen.LogLevel != current.LogLevel)
            {
                if (chosen.LogLevel == LogDetail.Off)
                    await TurnLogOffAsync();
                else
                    SetLogLevel(chosen.LogLevel);
            }
            if (chosen == current)
                return;
            if (restartNeeded && await _dialogs.ConfirmAsync(
                    "IronRDP's log keeps the old number of days until Converge restarts.\n\nRestart Converge now? Connected sessions are asked about first."))
            {
                _lifetime.Restart();
                return;
            }
            if (chosen.LogLevel != LogDetail.Off)
                StatusMessage = $"Settings saved: log level {chosen.LogLevel}, logs kept {(chosen.LogDaysKept == 0 ? "forever" : $"{chosen.LogDaysKept} days")}"
                    + (chosen.CommandKey != current.CommandKey ? $", Cmd sent as {(chosen.CommandKey == CommandKey.Control ? "Ctrl" : "the Windows key")}." : ".");
        }

        // System keys cannot be taken for a remote desktop (at most once a run, from
        // KeyboardSettings): said in a notice unless the user asked not to be told;
        // ticking "Don't show this again" turns it off, Settings turns it back on
        private async Task ShowSystemKeysNoticeAsync(string message)
        {
            if (!_keyboard.ShowSystemKeysNotice)
                return;
            if (await _dialogs.ShowNoticeAsync("System keys", message))
                _keyboard.SetShowSystemKeysNotice(false);
        }

        private void SetLogLevel(LogDetail level)
        {
            _log.SetLevel(level);
            StatusMessage = $"Log level: {level}.";
        }

        // Off first, then the question: cancelling it still leaves the log off
        public async Task TurnLogOffAsync()
        {
            if (_log.Level == LogDetail.Off)
                return;
            SetLogLevel(LogDetail.Off);
            var ironRdp = _log.IronRdpLogRunning
                ? "\n\nIronRDP's log, started at Debug, keeps writing until Converge is restarted."
                : "";
            if (!await _dialogs.ConfirmAsync($"Logging is off. Delete the existing log files too?{ironRdp}"))
            {
                StatusMessage = "Log level: Off. Existing log files kept.";
                return;
            }
            var failed = _log.DeleteLogs();
            StatusMessage = failed == 0
                ? "Log level: Off. Log files deleted."
                : $"Log level: Off. {failed} log file(s) could not be deleted (in use) - see Help --> Open Log Folder.";
        }

        // Help --> Open Log Folder
        [RelayCommand]
        private Task OpenLogFolder() => _log.OpenFolderAsync();

        // Saves a zip of the database wherever the user chooses. The dialog opens in
        // the last folder chosen, or the database's own folder the first time.
        [RelayCommand]
        private async Task Backup()
        {
            var start = ExistingFolder(_settings.Get(SettingsService.LastBackupFolder)) ?? _backup.DatabaseFolder;
            var path = await _dialogs.PickSaveFileAsync(
                "Back Up Converge", BackupService.SuggestedFileName(DateTime.Now), start, "Converge backup", "*.zip");
            if (path is null)
                return;

            try
            {
                await Task.Run(() => _backup.CreateBackup(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Serilog.Log.Error(ex, "Backup failed");
                await _dialogs.ShowMessageAsync(
                    Sentences($"The backup could not be saved in {System.IO.Path.GetDirectoryName(path)}.", FileProblems.Cause(ex))
                    + "\n\nChoose another folder, or check that the drive or network share is connected and that you can save files there. "
                    + FileProblems.SeeLog,
                    "Backup Failed");
                return;
            }

            _settings.Set(SettingsService.LastBackupFolder, System.IO.Path.GetDirectoryName(path)!);
            StatusMessage = $"Backed up to {path}.";
        }

        // Brings another Converge database or backup in, into its own "Imported"
        // folder. Asks for that database's master password, again if it is wrong.
        [RelayCommand]
        private async Task Import()
        {
            var start = ExistingFolder(_settings.Get(SettingsService.LastImportFolder))
                        ?? ExistingFolder(_settings.Get(SettingsService.LastBackupFolder))
                        ?? _backup.DatabaseFolder;
            var path = await _dialogs.PickOpenFileAsync(
                "Import Connections", start, "Converge database or backup", ["*.db", "*.zip"]);
            if (path is null)
                return;
            _settings.Set(SettingsService.LastImportFolder, System.IO.Path.GetDirectoryName(path)!);

            var name = System.IO.Path.GetFileName(path);
            if (_import.IsCurrentDatabase(path))
            {
                await _dialogs.ShowMessageAsync($"{name} is the database Converge has open. Choose another database or a backup.");
                return;
            }

            var prompt = $"Enter the master password for {name}:";
            while (true)
            {
                var password = await _dialogs.PromptPasswordAsync("Import Connections", prompt);
                if (password is null)
                    return;

                StatusMessage = $"Importing {name}...";
                ImportResult result;
                try
                {
                    result = await Task.Run(() => _import.ImportAsync(path, password, DateTime.Now));
                }
                catch (Exception ex)
                {
                    Serilog.Log.Error(ex, "Import failed");
                    StatusMessage = string.Empty;
                    await _dialogs.ShowMessageAsync(
                        Sentences($"{name} could not be imported. Nothing was added.", FileProblems.Cause(ex))
                        + "\n\nCheck that it is a Converge database or backup and that no other program has it open, then try again. "
                        + FileProblems.SeeLog,
                        "Import Failed");
                    return;
                }

                switch (result.Status)
                {
                    case ImportStatus.WrongPassword:
                        StatusMessage = string.Empty;
                        prompt = $"That password did not open {name}, or it is not a Converge database. Enter its master password:";
                        continue;
                    case ImportStatus.NotAConvergeDatabase:
                        StatusMessage = string.Empty;
                        await _dialogs.ShowMessageAsync($"{name} does not contain a Converge database.");
                        return;
                    case ImportStatus.SameDatabase:
                        StatusMessage = string.Empty;
                        await _dialogs.ShowMessageAsync($"{name} is the database Converge has open. Choose another database or a backup.");
                        return;
                }

                await ReloadTreeAsync();
                StatusMessage = $"Imported {Count(result.Connections, "connection")} in {Count(result.Folders, "folder")} from {name}, into '{result.FolderName}'.";
                return;
            }
        }

        // Brings in a Remote Desktop Manager vault exported as JSON (plain or encrypted), into
        // a top-level folder the user names (an existing one or a new one), then
        // offers to delete the export - it holds RDM's passwords, which anyone can
        // unscramble.
        [RelayCommand]
        private async Task ImportRdm()
        {
            var start = ExistingFolder(_settings.Get(SettingsService.LastImportFolder)) ?? _backup.DatabaseFolder;
            var path = await _dialogs.PickOpenFileAsync(
                "Import from Remote Desktop Manager", start, "Remote Desktop Manager export (.json)", ["*.json"]);
            if (path is null)
                return;
            _settings.Set(SettingsService.LastImportFolder, System.IO.Path.GetDirectoryName(path)!);

            var name = System.IO.Path.GetFileName(path);
            RdmExportKind kind;
            try
            {
                kind = await Task.Run(() => _rdmImport.Inspect(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Serilog.Log.Error(ex, "Reading a Remote Desktop Manager export failed");
                await _dialogs.ShowMessageAsync(CouldNotRead(name, ex), "Import Failed");
                return;
            }
            if (kind == RdmExportKind.NotAnRdmExport)
            {
                await ShowNotAnRdmExportAsync(name);
                return;
            }

            // An encrypted export: the password it was exported with, asked again
            // until it opens the file
            string? password = null;
            if (kind == RdmExportKind.Encrypted)
            {
                var prompt = $"{name} is encrypted. Enter the password it was exported with:";
                while (true)
                {
                    password = await _dialogs.PromptPasswordAsync("Import from Remote Desktop Manager", prompt);
                    if (password is null)
                        return;
                    var tried = password;
                    if (await Task.Run(() => _rdmImport.PasswordOpens(path, tried)))
                        break;
                    prompt = $"That password did not open {name}. Enter the password it was exported with:";
                }
            }

            var folderName = await _dialogs.PromptAsync("Import from Remote Desktop Manager",
                "Import into which top-level folder? A folder with this name is used if there is one; otherwise it is created.",
                RdmImportService.DefaultFolderName);
            if (string.IsNullOrWhiteSpace(folderName))
                return;

            var passwordZip = await PickRdmPasswordZipAsync(start);

            StatusMessage = $"Importing {name}...";
            RdmImportResult result;
            try
            {
                result = await Task.Run(() => _rdmImport.ImportAsync(path, folderName, password, passwordZip));
            }
            catch (Exception ex)
            {
                Serilog.Log.Error(ex, "Remote Desktop Manager import failed");
                StatusMessage = string.Empty;
                await _dialogs.ShowMessageAsync(
                    Sentences($"{name} could not be imported. Nothing was added.", FileProblems.Cause(ex))
                    + "\n\nCheck that no other program has it open, then try again. "
                    + FileProblems.SeeLog,
                    "Import Failed");
                return;
            }

            if (result.Status != RdmImportStatus.Imported)
            {
                // The password was checked above, so only a file changed in
                // between gets here
                StatusMessage = string.Empty;
                await ShowNotAnRdmExportAsync(name);
                return;
            }

            await ReloadTreeAsync();
            var skipped = result.Skipped > 0 ? $" Skipped {(result.Skipped == 1 ? "1 entry" : $"{result.Skipped} entries")} Converge does not open." : "";
            var passwords = passwordZip is null
                ? " Passwords are not imported."
                : $" Passwords set for {Count(result.PasswordsSet, "connection")}"
                  + (result.PasswordsNotMatched > 0 ? $"; {result.PasswordsNotMatched} from the CSV matched no single connection." : ".");
            StatusMessage = $"Imported {Count(result.Connections, "connection")} from {name} into '{result.FolderName}'.{passwords}{skipped}";

            var why = password is not null
                ? "Converge no longer needs it. It is protected by the password it was exported with."
                : result.HadPasswords
                    ? "It still holds your Remote Desktop Manager passwords, scrambled in a way anyone can undo."
                    : "Converge no longer needs it.";
            await OfferToDeleteAsync(path, why);
            if (passwordZip is not null)
                await OfferToDeleteAsync(passwordZip.Path, passwordZip.Password is not null
                    ? "It holds your Remote Desktop Manager passwords, protected only by its zip password."
                    : "It holds your Remote Desktop Manager passwords in plain text.");
        }

        private async Task OfferToDeleteAsync(string path, string why)
        {
            if (!await _dialogs.ConfirmAsync($"Delete {path}? {why}"))
                return;
            try
            {
                _rdmImport.DeleteExport(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Serilog.Log.Error(ex, "Deleting an imported export failed");
                await _dialogs.ShowMessageAsync(
                    Sentences($"{System.IO.Path.GetFileName(path)} could not be deleted.", FileProblems.Cause(ex))
                    + $"\n\nDelete it yourself from {System.IO.Path.GetDirectoryName(path)}. {why}",
                    "Delete Failed");
            }
        }

        // RDM's passwords are not in the JSON export. They can come from its
        // "Export vault (CSV)" zip: picked here, its password asked until it opens.
        // Null: no passwords, each connection asks the first time it opens.
        private async Task<RdmPasswordZip?> PickRdmPasswordZipAsync(string? startFolder)
        {
            const string title = "Import from Remote Desktop Manager";
            if (!await _dialogs.ConfirmAsync(
                    "Fill in the connection passwords? They are not in this export. In Remote Desktop Manager, use File > Export > Export vault (CSV) and save it as a password-protected zip, then pick that zip next.\n\nWithout it, each connection asks for its password the first time it opens."))
                return null;

            while (true)
            {
                var zip = await _dialogs.PickOpenFileAsync(title, startFolder, "Remote Desktop Manager CSV export (.zip)", ["*.zip"]);
                if (zip is null)
                    return null;
                var zipName = System.IO.Path.GetFileName(zip);

                string? zipPassword = null;
                var prompt = $"{zipName} is encrypted. Enter its zip password:";
                while (true)
                {
                    var tried = zipPassword;
                    RdmPasswordZipStatus status;
                    try
                    {
                        status = await Task.Run(() => _rdmImport.CheckPasswordZip(zip, tried));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Serilog.Log.Error(ex, "Reading a Remote Desktop Manager password zip failed");
                        await _dialogs.ShowMessageAsync(CouldNotRead(zipName, ex), "Import Failed");
                        break;
                    }
                    if (status == RdmPasswordZipStatus.Opened)
                        return new RdmPasswordZip(zip, zipPassword);
                    if (status == RdmPasswordZipStatus.NotAPasswordExport)
                    {
                        await _dialogs.ShowMessageAsync($"{zipName} is not a Remote Desktop Manager CSV export. It needs to be a zip holding the file from File > Export > Export vault (CSV).");
                        break;
                    }
                    if (zipPassword is not null)
                        prompt = $"That password did not open {zipName}. Enter its zip password:";
                    zipPassword = await _dialogs.PromptPasswordAsync(title, prompt);
                    if (zipPassword is null)
                        return null;
                }
            }
        }

        private Task ShowNotAnRdmExportAsync(string name) => _dialogs.ShowMessageAsync(
            $"{name} is not a Remote Desktop Manager export Converge can read. In Remote Desktop Manager, use File > Export > Export vault (.json).");

        private static string? ExistingFolder(string? path) =>
            !string.IsNullOrWhiteSpace(path) && System.IO.Directory.Exists(path) ? path : null;

        // A file that could not be opened: what failed, why if it has a plain
        // name, and what to try
        private static string CouldNotRead(string name, Exception ex) =>
            Sentences($"{name} could not be read.", FileProblems.Cause(ex))
            + "\n\nCheck that the file is still there and that no other program has it open, then try again. "
            + FileProblems.SeeLog;

        private static string Sentences(string first, string second) =>
            second.Length == 0 ? first : $"{first} {second}";

        private static string Lower(string sentence) => char.ToLowerInvariant(sentence[0]) + sentence[1..];

        private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

        [RelayCommand]
        private async Task ChangePassword()
        {
            if (await _dialogs.ChangeMasterPasswordAsync())
                await _dialogs.ShowMessageAsync("Password changed successfully.");
        }

        // What a drag carries: the whole selection when the dragged row is part of
        // it, otherwise just that row
        public IReadOnlyList<ConnectionTreeItem> DragItems(ConnectionTreeItem pressed) =>
            SelectedItems.Contains(pressed) ? SelectedItems : [pressed];

        // Drag and drop. Connections and folders can be dragged, several at once;
        // nothing lands on itself, and a folder never goes inside itself or one of
        // its own folders.
        public static bool CanDrop(IReadOnlyList<ConnectionTreeItem> dragged, ConnectionTreeItem? target)
        {
            if (dragged.Count == 0 || dragged.Any(d => d.Connection is null && d.FolderId is null))
                return false;
            if (target is not null && dragged.Any(d => ReferenceEquals(d, target)))
                return false;
            // The drop target - a folder, or a connection whose folder the items would
            // land in - must not be inside a dragged folder
            return target is null || !dragged.Any(d => d.Connection is null && Contains(d, target));
        }

        public static bool CanDrop(ConnectionTreeItem? dragged, ConnectionTreeItem? target) =>
            dragged is not null && CanDrop([dragged], target);

        private static bool Contains(ConnectionTreeItem folder, ConnectionTreeItem item) =>
            folder.Children.Any(c => ReferenceEquals(c, item) || Contains(c, item));

        // Where on a folder row a drop lands: the top part of the row puts dragged
        // folders just above that folder, beside it; anywhere else on it, into it.
        // Connections always go into it - they are listed below the folders.
        public static DropPlace PlaceFor(IReadOnlyList<ConnectionTreeItem> dragged, ConnectionTreeItem? target, bool topOfRow) =>
            topOfRow && target is { Connection: null, FolderId: not null } && dragged.Any(d => d.Connection is null)
                ? DropPlace.Before
                : DropPlace.Into;

        // Target rules: a folder --> into that folder (connections at its end), or
        // with DropPlace.Before, folders just above it in its own folder; a
        // connection --> its folder, connections just above it; empty space
        // (null) --> the top level.
        public async Task MoveAsync(IReadOnlyList<ConnectionTreeItem> dragged, ConnectionTreeItem? target, DropPlace place = DropPlace.Into)
        {
            Serilog.Log.Debug("Drop: {Items} onto {Target} ({Place})",
                string.Join(", ", dragged.Select(d => d.Name)), target?.Name ?? "empty space", place);
            if (!CanDrop(dragged, target))
                return;

            int? folderId = null;
            int? beforeConnectionId = null;
            int? beforeFolderId = null;
            string where = "the top level";

            if (place == DropPlace.Before && target is { Folder: Folder beside, FolderId: int besideId })
            {
                folderId = beside.ParentId;
                beforeFolderId = besideId;
                where = folderId is int parent && FolderName(parent) is string name ? $"'{name}'" : "the top level";
            }
            else if (target?.FolderId is int targetFolderId)
            {
                folderId = targetFolderId;
                where = $"'{target.Name}'";
            }
            else if (target?.Connection is Connection targetConnection)
            {
                folderId = targetConnection.FolderId;
                beforeConnectionId = targetConnection.Id;
                where = folderId is int id && FolderName(id) is string name ? $"'{name}'" : "the top level";
            }

            await MoveItemsAsync(dragged, folderId, beforeConnectionId, where, beforeFolderId);
        }

        public Task MoveAsync(ConnectionTreeItem dragged, ConnectionTreeItem? target) => MoveAsync([dragged], target);

        private string? FolderName(int folderId)
        {
            static Folder? Find(IEnumerable<FolderNode> nodes, int id)
            {
                foreach (var node in nodes)
                {
                    if (node.Folder.Id == id)
                        return node.Folder;
                    if (Find(node.Folders, id) is Folder found)
                        return found;
                }
                return null;
            }
            return _tree is null ? null : Find(_tree.Folders, folderId)?.Name;
        }

        private async Task MoveItemsAsync(IReadOnlyList<ConnectionTreeItem> items, int? folderId, int? beforeConnectionId, string where, int? beforeFolderId = null)
        {
            var folders = items.Where(i => i.Connection is null && i.FolderId is not null).Select(i => i.FolderId!.Value).ToList();
            var connections = items.Where(i => i.Connection is not null).Select(i => i.Connection!.Id).ToList();
            try
            {
                if (!await _connections.MoveItemsAsync(folders, connections, folderId, beforeConnectionId, beforeFolderId))
                {
                    await _dialogs.ShowMessageAsync("A folder cannot be moved into itself or one of its own folders.\n\nChoose a folder outside the ones being moved.");
                    return;
                }
                await ReloadTreeAsync();
                StatusMessage = items.Count == 1
                    ? $"Moved '{items[0].Name}' to {where}."
                    : $"Moved {items.Count} items to {where}.";
            }
            catch (Exception ex)
            {
                Serilog.Log.Error(ex, "Moving {Count} items failed", items.Count);
                await _dialogs.ShowMessageAsync($"The move failed and nothing was changed.\n\nTry again. If it keeps failing, {Lower(FileProblems.SeeLog)}");
            }
        }

        // Right-click --> Move to Folder: the selection into a folder chosen from a
        // list, for moves that dragging across a long list makes awkward
        private bool CanMoveToFolder() => SelectedItems.Count > 0;

        [RelayCommand(CanExecute = nameof(CanMoveToFolder))]
        private async Task MoveToFolder()
        {
            var items = SelectedItems;
            if (items.Count == 0 || _tree is null)
                return;

            // Every folder except the ones moving and what is inside them
            var moving = items.Where(i => i.Connection is null).Select(i => i.FolderId).OfType<int>().ToHashSet();
            var choices = new List<FolderChoice> { new("(Top level)", null) };
            void Add(IEnumerable<FolderNode> nodes, string path)
            {
                foreach (var node in nodes)
                {
                    if (moving.Contains(node.Folder.Id))
                        continue;
                    var label = path.Length == 0 ? node.Folder.Name : $"{path} / {node.Folder.Name}";
                    choices.Add(new FolderChoice(label, node.Folder.Id));
                    Add(node.Folders, label);
                }
            }
            Add(_tree.Folders, "");

            var what = items.Count == 1 ? $"'{items[0].Name}'" : $"{items.Count} items";
            var choice = await _dialogs.PickTargetFolderAsync($"Move {what} to:", choices);
            if (choice is null)
                return;
            await MoveItemsAsync(items, choice.FolderId, null, choice.FolderId is null ? "the top level" : $"'{choice.Label}'");
        }

        // Toggles the left pane open/closed.
        [RelayCommand]
        private void TogglePane()
        {
            if (IsPaneOpen)
            {
                _lastExpandedWidth = LeftPaneWidth.Value;
                LeftPaneWidth = new GridLength(CollapsedPaneWidth);
                IsPaneOpen = false;
            }
            else
            {
                LeftPaneWidth = new GridLength(_lastExpandedWidth);
                IsPaneOpen = true;
            }
        }

        // Updates the last expanded width when the pane is resized.
        partial void OnLeftPaneWidthChanged(GridLength value)
        {
            if (IsPaneOpen && value.Value > CollapsedPaneWidth)
            {
                _lastExpandedWidth = value.Value;
            }
        }

        // Updates the last expanded width for restoring the left pane size.
        public void UpdateLastExpandedWidth(double newWidth)
        {
            if (newWidth > CollapsedPaneWidth)
                _lastExpandedWidth = newWidth;
        }
    }
}
