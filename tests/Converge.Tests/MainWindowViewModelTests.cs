using Converge.Data;
using Converge.Data.Services;
using Converge.Models;
using Converge.Services;
using Converge.Sessions;
using Converge.ViewModels;

namespace Converge.Tests;

public sealed class MainWindowViewModelTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly ConnectionService _connections;
    private readonly FakeDialogs _dialogs = new();
    private readonly SessionManager _sessions = new(new TestSessionFactory());
    private readonly FakeLinks _links = new();
    private readonly FakeLogSettings _log = new();
    private readonly FakeKeyboardSettings _keyboard = new();
    private readonly FakeWindows _windows = new();
    private readonly FakeLifetime _lifetime = new();
    private readonly FakePlaces _places = new();
    private readonly Vault _vault = new(iterations: 1_000);
    private readonly MainWindowViewModel _vm;

    public MainWindowViewModelTests()
    {
        _connections = new ConnectionService(_database);
        _vm = CreateViewModel(_database);
    }

    private MainWindowViewModel CreateViewModel(TestDatabase database) => new(
        new ConnectionService(database),
        new SettingsService(database),
        new VaultStore(database, _vault, database.File),
        _dialogs,
        _sessions,
        _links,
        new BackupService(database.File),
        new ImportService(database, _vault, database.File),
        new RdmImportService(database, _vault),
        _log,
        _windows,
        _lifetime,
        _places,
        _keyboard);

    public void Dispose() => _database.Dispose();

    private static Connection NewConnection(string name, int? folderId = null, string protocol = "SSH") => new()
    {
        Name = name,
        Host = name + ".example",
        Port = 22,
        Protocol = protocol,
        AuthType = "Password",
        FolderId = folderId
    };

    private ConnectionTreeItem Find(string name) => Find(_vm.ConnectionTreeItems, name)
        ?? throw new InvalidOperationException($"'{name}' is not in the tree.");

    private static ConnectionTreeItem? Find(IEnumerable<ConnectionTreeItem> items, string name)
    {
        foreach (var item in items)
        {
            if (item.Name == name) return item;
            var inner = Find(item.Children, name);
            if (inner is not null) return inner;
        }
        return null;
    }

    [Fact]
    public async Task First_start_creates_the_vault_with_the_password_given()
    {
        using var fresh = new TestDatabase(fresh: true);
        _dialogs.NewMasterPassword = "secret";

        var vm = CreateViewModel(fresh);
        Assert.True(await vm.StartAsync());
        Assert.Equal(DatabaseState.Encrypted, fresh.File.State);
        Assert.StartsWith("Master password set.", vm.StatusMessage);
        Assert.True(new VaultStore(fresh, new Vault(iterations: 1_000), fresh.File).Exists());
    }

    [Fact]
    public async Task Start_fails_when_the_user_backs_out_of_the_password_prompt()
    {
        using var fresh = new TestDatabase(fresh: true);
        _dialogs.NewMasterPassword = null;

        Assert.False(await CreateViewModel(fresh).StartAsync());
        Assert.Equal(DatabaseState.Missing, fresh.File.State);
    }

    [Fact]
    public async Task Empty_list_says_so_in_words_not_as_a_row_and_the_session_area_says_to_add_one()
    {
        await _vm.ReloadTreeAsync();

        Assert.Empty(_vm.ConnectionTreeItems);
        Assert.True(_vm.IsListEmpty);
        Assert.Contains("No connections yet", _vm.EmptyListText);
        Assert.Contains("New", _vm.SessionAreaHint);
        Assert.DoesNotContain("Double-click a connection", _vm.SessionAreaHint);
    }

    [Fact]
    public async Task Adding_the_first_connection_clears_the_empty_state()
    {
        await _vm.ReloadTreeAsync();
        _dialogs.EditorResult = NewConnection("web");

        await _vm.NewConnectionCommand.ExecuteAsync(null);

        Assert.False(_vm.IsListEmpty);
        Assert.Equal("Double-click a connection to open it.", _vm.SessionAreaHint);
    }

    [Fact]
    public async Task A_filter_that_matches_nothing_says_so_and_clearing_it_brings_the_list_back()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();

        _vm.FilterText = "zzz";
        Assert.Empty(_vm.ConnectionTreeItems);
        Assert.Equal("No connections match 'zzz'.", _vm.EmptyListText);
        Assert.Equal("Double-click a connection to open it.", _vm.SessionAreaHint);

        _vm.FilterText = "";
        Assert.False(_vm.IsListEmpty);
        Assert.Single(_vm.ConnectionTreeItems);
    }

    [Fact]
    public async Task Commands_that_need_a_selection_are_disabled_without_one()
    {
        var folderId = await _connections.CreateFolderAsync("Servers", null);
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();

        Assert.False(_vm.EditConnectionCommand.CanExecute(null));
        Assert.False(_vm.DeleteConnectionCommand.CanExecute(null));
        Assert.False(_vm.ConnectCommand.CanExecute(null));
        Assert.False(_vm.DeleteFolderCommand.CanExecute(null));

        _vm.SelectedItem = Find("web");
        Assert.True(_vm.EditConnectionCommand.CanExecute(null));
        Assert.True(_vm.DeleteConnectionCommand.CanExecute(null));
        Assert.True(_vm.ConnectCommand.CanExecute(null));
        Assert.False(_vm.DeleteFolderCommand.CanExecute(null));

        _vm.SelectedItem = Find("Servers");
        Assert.False(_vm.EditConnectionCommand.CanExecute(null));
        Assert.True(_vm.DeleteFolderCommand.CanExecute(null));
    }

    [Fact]
    public async Task Selection_kind_follows_the_selected_row()
    {
        await _connections.CreateFolderAsync("Servers", null);
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();

        _vm.SelectedItem = Find("web");
        Assert.True(_vm.IsConnectionSelected);
        Assert.False(_vm.IsFolderSelected);
        Assert.False(_vm.IsNothingSelected);

        _vm.SelectedItem = Find("Servers");
        Assert.False(_vm.IsConnectionSelected);
        Assert.True(_vm.IsFolderSelected);

        _vm.SelectedItem = null;
        Assert.True(_vm.IsNothingSelected);
    }

    [Fact]
    public async Task Rename_offers_the_current_name_and_renames_connections_and_folders()
    {
        await _connections.CreateFolderAsync("Servers", null);
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        Assert.False(_vm.RenameCommand.CanExecute(null));

        _vm.SelectedItem = Find("web");
        _dialogs.PromptAnswer = "website";
        await _vm.RenameCommand.ExecuteAsync(null);
        Assert.Equal("web", _dialogs.LastPromptInitialText);

        _vm.SelectedItem = Find("Servers");
        _dialogs.PromptAnswer = "Hosts";
        await _vm.RenameCommand.ExecuteAsync(null);

        Assert.NotNull(Find(_vm.ConnectionTreeItems, "website"));
        Assert.NotNull(Find(_vm.ConnectionTreeItems, "Hosts"));
        Assert.Contains("Hosts", _vm.StatusMessage);
    }

    [Fact]
    public async Task Rename_does_nothing_on_cancel()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        _dialogs.PromptAnswer = null;

        await _vm.RenameCommand.ExecuteAsync(null);

        Assert.NotNull(Find(_vm.ConnectionTreeItems, "web"));
        Assert.Equal(string.Empty, _vm.StatusMessage);
    }

    [Fact]
    public async Task The_delete_key_deletes_the_selected_connection_or_folder_after_asking()
    {
        await _connections.CreateFolderAsync("Servers", null);
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        Assert.False(_vm.DeleteSelectedCommand.CanExecute(null));

        _vm.SelectedItem = Find("web");
        _dialogs.ConfirmAnswer = false;
        await _vm.DeleteSelectedCommand.ExecuteAsync(null);
        Assert.NotNull(Find(_vm.ConnectionTreeItems, "web"));

        _dialogs.ConfirmAnswer = true;
        await _vm.DeleteSelectedCommand.ExecuteAsync(null);
        Assert.Null(Find(_vm.ConnectionTreeItems, "web"));

        _vm.SelectedItem = Find("Servers");
        await _vm.DeleteSelectedCommand.ExecuteAsync(null);
        Assert.Null(Find(_vm.ConnectionTreeItems, "Servers"));
    }

    [Fact]
    public async Task Duplicate_opens_the_copy_in_the_editor_and_saves_it_in_the_same_folder()
    {
        var folder = await _connections.CreateFolderAsync("Servers", null);
        await _connections.AddConnectionAsync(NewConnection("web", folder));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        Assert.True(_vm.DuplicateConnectionCommand.CanExecute(null));

        _dialogs.EditorResult = null;
        await _vm.DuplicateConnectionCommand.ExecuteAsync(null);
        Assert.Equal("web (copy)", _dialogs.LastEdited?.Name);
        Assert.Single((await _connections.GetTreeAsync()).Folders[0].Connections);

        _dialogs.EditorResult = ConnectionService.DuplicateOf(Find("web").Connection!);
        _dialogs.EditorResult.FolderId = null;
        await _vm.DuplicateConnectionCommand.ExecuteAsync(null);

        var names = (await _connections.GetTreeAsync()).Folders[0].Connections.Select(c => c.Name);
        Assert.Equal(["web", "web (copy)"], names);
    }

    [Fact]
    public async Task Help_opens_the_help_book()
    {
        await _vm.HelpCommand.ExecuteAsync(null);

        Assert.Equal([MainWindowViewModel.HelpUrl], _links.Opened);
    }

    [Fact]
    public async Task Backup_opens_in_the_database_folder_first_then_the_last_folder_chosen()
    {
        var folder = Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            _dialogs.SaveFileAnswer = Path.Combine(folder, "backup.zip");
            await _vm.BackupCommand.ExecuteAsync(null);

            Assert.Equal(Path.GetDirectoryName(_database.File.Path), _dialogs.LastSaveStartFolder);
            Assert.StartsWith("converge-backup-", _dialogs.LastSuggestedName);
            Assert.True(File.Exists(Path.Combine(folder, "backup.zip")));
            Assert.Contains("backup.zip", _vm.StatusMessage);

            _dialogs.SaveFileAnswer = null;
            await _vm.BackupCommand.ExecuteAsync(null);
            Assert.Equal(folder, _dialogs.LastSaveStartFolder);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Import_asks_again_after_a_wrong_password_and_reports_what_came_in()
    {
        using var other = new TestDatabase(fresh: true);
        var otherVault = new Vault(iterations: 1_000);
        new VaultStore(other, otherVault, other.File).Create("other password");
        await new ConnectionService(other).AddConnectionAsync(NewConnection("remote"));
        var folder = Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var backup = Path.Combine(folder, "home.zip");
        new BackupService(other.File).CreateBackup(backup);
        using (var db = _database.CreateDbContext())
            _vault.Create(db, "mine");
        try
        {
            _dialogs.OpenFileAnswer = backup;
            _dialogs.PasswordAnswer = "wrong";
            _dialogs.NextPasswordAnswer = "other password";

            await _vm.ImportCommand.ExecuteAsync(null);

            Assert.Equal(2, _dialogs.PasswordPrompts.Count);
            Assert.Contains("did not open", _dialogs.PasswordPrompts[1]);
            Assert.NotNull(Find(_vm.ConnectionTreeItems, "remote"));
            Assert.Contains("Imported 1 connection in 0 folders from home.zip", _vm.StatusMessage);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rdm_import_asks_for_the_folder_then_offers_to_delete_the_export(bool delete)
    {
        var folder = Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var export = Path.Combine(folder, "rdm.json");
        File.WriteAllText(export, RdmImportTests.Sample);
        try
        {
            _dialogs.OpenFileAnswer = export;
            _dialogs.PromptAnswer = "From RDM";
            _dialogs.ConfirmAnswers.Enqueue(false); // no passwords zip
            _dialogs.ConfirmAnswer = delete;

            await _vm.ImportRdmCommand.ExecuteAsync(null);

            Assert.Equal(RdmImportService.DefaultFolderName, _dialogs.LastPromptInitialText);
            Assert.NotNull(Find(_vm.ConnectionTreeItems, "From RDM"));
            Assert.NotNull(Find(_vm.ConnectionTreeItems, "web"));
            Assert.Contains("Imported 6 connections from rdm.json into 'From RDM'", _vm.StatusMessage);
            Assert.Contains("Skipped 2 entries", _vm.StatusMessage);
            Assert.Contains("passwords", _dialogs.LastConfirmMessage);
            Assert.Equal(!delete, File.Exists(export));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Rdm_import_of_an_encrypted_export_asks_for_its_password_again_until_it_opens()
    {
        var export = Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N") + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(export)!);
        File.WriteAllText(export, RdmImportTests.Encrypted(RdmImportTests.Sample, "secret"));
        try
        {
            _dialogs.OpenFileAnswer = export;
            _dialogs.PasswordAnswer = "wrong";
            _dialogs.NextPasswordAnswer = "secret";
            _dialogs.PromptAnswer = "RDM";
            _dialogs.ConfirmAnswer = false;

            await _vm.ImportRdmCommand.ExecuteAsync(null);

            Assert.Equal(2, _dialogs.PasswordPrompts.Count);
            Assert.Contains("is encrypted", _dialogs.PasswordPrompts[0]);
            Assert.Contains("did not open", _dialogs.PasswordPrompts[1]);
            Assert.NotNull(Find(_vm.ConnectionTreeItems, "web"));
            Assert.Contains("protected by the password", _dialogs.LastConfirmMessage);
        }
        finally
        {
            File.Delete(export);
        }
    }

    [Fact]
    public async Task Rdm_import_with_the_csv_zip_asks_its_password_until_it_opens_and_offers_to_delete_both()
    {
        var folder = Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var export = Path.Combine(folder, "rdm.json");
        var zip = Path.Combine(folder, "rdm.zip");
        File.WriteAllText(export, RdmImportTests.Sample);
        RdmImportTests.WriteZip(zip, RdmImportTests.PasswordCsv, "zip secret");
        using (var db = _database.CreateDbContext())
            _vault.Create(db, "master");
        try
        {
            _dialogs.OpenFileAnswers.Enqueue(export);
            _dialogs.OpenFileAnswers.Enqueue(zip);
            _dialogs.PromptAnswer = "RDM";
            _dialogs.PasswordAnswer = "wrong";
            _dialogs.NextPasswordAnswer = "zip secret";
            _dialogs.ConfirmAnswers.Enqueue(true); // fill in passwords
            _dialogs.ConfirmAnswer = true; // delete both

            await _vm.ImportRdmCommand.ExecuteAsync(null);

            Assert.Equal(2, _dialogs.PasswordPrompts.Count);
            Assert.Contains("is encrypted", _dialogs.PasswordPrompts[0]);
            Assert.Contains("did not open", _dialogs.PasswordPrompts[1]);
            Assert.Contains("Passwords set for 4 connections; 3 from the CSV matched no single connection.", _vm.StatusMessage);
            Assert.Contains("zip password", _dialogs.LastConfirmMessage);
            Assert.False(File.Exists(export));
            Assert.False(File.Exists(zip));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Rdm_import_cancelled_at_the_folder_question_adds_nothing_and_keeps_the_file()
    {
        var export = Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N") + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(export)!);
        File.WriteAllText(export, RdmImportTests.Sample);
        try
        {
            _dialogs.OpenFileAnswer = export;
            _dialogs.PromptAnswer = null;

            await _vm.ImportRdmCommand.ExecuteAsync(null);

            Assert.DoesNotContain(_vm.ConnectionTreeItems, i => i.Connection is not null || i.FolderId is not null);
            Assert.Equal(0, _dialogs.ConfirmCount);
            Assert.True(File.Exists(export));
        }
        finally
        {
            File.Delete(export);
        }
    }

    [Fact]
    public async Task Rdm_import_of_another_file_says_how_to_export()
    {
        var export = Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N") + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(export)!);
        File.WriteAllText(export, "{}");
        try
        {
            _dialogs.OpenFileAnswer = export;
            _dialogs.PromptAnswer = "RDM";
            _dialogs.ConfirmAnswers.Enqueue(false); // no passwords zip

            await _vm.ImportRdmCommand.ExecuteAsync(null);

            Assert.Contains(_dialogs.Messages, m => m.Contains("Export vault (.json)"));
            Assert.Equal(1, _dialogs.ConfirmCount); // the passwords question; no offer to delete
        }
        finally
        {
            File.Delete(export);
        }
    }

    [Fact]
    public async Task Import_refuses_the_open_database()
    {
        _dialogs.OpenFileAnswer = _database.File.Path;

        await _vm.ImportCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.PasswordPrompts);
        Assert.Contains("the database Converge has open", Assert.Single(_dialogs.Messages));
    }

    [Fact]
    public async Task A_failed_backup_says_what_failed_and_what_to_try_without_the_system_message()
    {
        // A folder that has gone away since it was chosen (a share disconnected)
        var gone = Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N"));
        _dialogs.SaveFileAnswer = Path.Combine(gone, "backup.zip");

        await _vm.BackupCommand.ExecuteAsync(null);

        var message = Assert.Single(_dialogs.Messages);
        Assert.StartsWith($"The backup could not be saved in {gone}. The folder could not be found.", message);
        Assert.Contains("Choose another folder", message);
        Assert.Contains("Open Log Folder", message);
        Assert.DoesNotContain("Could not find a part of the path", message);
        Assert.Equal("Backup Failed", _dialogs.LastMessageTitle);
        Assert.DoesNotContain("Backed up", _vm.StatusMessage);
    }

    [Fact]
    public void File_problems_are_named_in_plain_words_and_unknown_ones_left_to_the_log()
    {
        Assert.Equal("Converge does not have permission to use it.", FileProblems.Cause(new UnauthorizedAccessException("Access to the path is denied.")));
        Assert.Equal("The folder could not be found.", FileProblems.Cause(new DirectoryNotFoundException()));
        Assert.Equal("The file could not be found.", FileProblems.Cause(new FileNotFoundException()));
        Assert.Equal("The drive is full.", FileProblems.Cause(new IOException("There is not enough space on the disk.",
            OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28)));
        Assert.Equal(string.Empty, FileProblems.Cause(new InvalidDataException("End of Central Directory record could not be found.")));
    }

    [Fact]
    public async Task About_opens_the_about_dialog()
    {
        await _vm.AboutCommand.ExecuteAsync(null);

        Assert.Equal(1, _dialogs.AboutShown);
    }

    [Fact]
    public async Task New_connection_goes_into_the_selected_folder()
    {
        var folderId = await _connections.CreateFolderAsync("Servers", null);
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("Servers");
        _dialogs.EditorResult = NewConnection("web");

        await _vm.NewConnectionCommand.ExecuteAsync(null);

        var tree = await _connections.GetTreeAsync();
        Assert.Equal("web", Assert.Single(tree.Folders[0].Connections).Name);
        Assert.Contains("web", _vm.StatusMessage);
    }

    [Fact]
    public async Task Delete_connection_does_nothing_when_not_confirmed()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        _dialogs.ConfirmAnswer = false;

        await _vm.DeleteConnectionCommand.ExecuteAsync(null);

        Assert.Single((await _connections.GetTreeAsync()).RootConnections);
        Assert.Equal(1, _dialogs.ConfirmCount);
    }

    [Fact]
    public async Task Delete_connection_deletes_when_confirmed()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");

        await _vm.DeleteConnectionCommand.ExecuteAsync(null);

        Assert.True((await _connections.GetTreeAsync()).IsEmpty);
        Assert.Contains("cannot be undone", _dialogs.LastConfirmMessage);
        Assert.Equal("Delete", _dialogs.LastConfirmButtons?.Confirm);
    }

    [Fact]
    public async Task Delete_folder_confirmation_counts_what_is_inside()
    {
        var parent = await _connections.CreateFolderAsync("Servers", null);
        var child = await _connections.CreateFolderAsync("Linux", parent);
        await _connections.AddConnectionAsync(NewConnection("web", child));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("Servers");

        await _vm.DeleteFolderCommand.ExecuteAsync(null);

        Assert.Equal("Delete the folder 'Servers' and the 1 connection and 1 folder in it?\n\nThis cannot be undone.", _dialogs.LastConfirmMessage);
        Assert.Equal(new ConfirmButtons("Delete Folder", "Delete", Destructive: true), _dialogs.LastConfirmButtons);
        Assert.True((await _connections.GetTreeAsync()).IsEmpty);
    }

    [Theory]
    [InlineData(0, 0, "Delete the folder 'Lab'? It is empty.")]
    [InlineData(0, 3, "Delete the folder 'Lab' and the 3 connections in it?")]
    [InlineData(2, 5, "Delete the folder 'Lab' and the 5 connections and 2 folders in it?")]
    public void Delete_folder_question_says_what_goes_with_it_and_that_it_cannot_be_undone(int folders, int connections, string question)
    {
        Assert.Equal(question + "\n\nThis cannot be undone.",
            MainWindowViewModel.DeleteFolderQuestion("Lab", new FolderContents(folders, connections)));
    }

    [Fact]
    public async Task Create_folder_goes_inside_the_selected_folder()
    {
        await _connections.CreateFolderAsync("Servers", null);
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("Servers");
        _dialogs.PromptAnswer = "Linux";

        await _vm.CreateFolderCommand.ExecuteAsync(null);

        Assert.Equal("Name of the new folder, inside 'Servers':", _dialogs.LastPrompt);
        var tree = await _connections.GetTreeAsync();
        Assert.Equal("Linux", Assert.Single(tree.Folders[0].Folders).Folder.Name);
    }

    [Fact]
    public async Task Create_folder_says_it_goes_at_the_top_level_when_a_connection_or_nothing_is_selected()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _dialogs.PromptAnswer = "Linux";

        await _vm.CreateFolderCommand.ExecuteAsync(null);
        Assert.Equal("Name of the new folder, at the top level:", _dialogs.LastPrompt);

        _vm.SelectedItem = Find("web");
        _dialogs.PromptAnswer = "Windows";
        await _vm.CreateFolderCommand.ExecuteAsync(null);
        Assert.Equal("Name of the new folder, at the top level:", _dialogs.LastPrompt);
        Assert.Equal(["Linux", "Windows"], (await _connections.GetTreeAsync()).Folders.Select(f => f.Folder.Name));
    }

    [Fact]
    public async Task Drop_on_a_folder_moves_to_the_end_of_it()
    {
        var folderId = await _connections.CreateFolderAsync("Servers", null);
        await _connections.AddConnectionAsync(NewConnection("db", folderId));
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();

        await _vm.MoveAsync(Find("web"), Find("Servers"));

        var tree = await _connections.GetTreeAsync();
        Assert.Equal(["db", "web"], tree.Folders[0].Connections.Select(c => c.Name));
    }

    [Fact]
    public async Task Drop_on_a_connection_moves_just_above_it_in_its_folder()
    {
        var folderId = await _connections.CreateFolderAsync("Servers", null);
        await _connections.AddConnectionAsync(NewConnection("db", folderId));
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();

        await _vm.MoveAsync(Find("web"), Find("db"));

        var tree = await _connections.GetTreeAsync();
        Assert.Equal(["web", "db"], tree.Folders[0].Connections.Select(c => c.Name));
    }

    [Fact]
    public async Task Drop_on_empty_space_moves_to_the_end_of_the_root()
    {
        var folderId = await _connections.CreateFolderAsync("Servers", null);
        await _connections.AddConnectionAsync(NewConnection("db", folderId));
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();

        await _vm.MoveAsync(Find("db"), null);

        var tree = await _connections.GetTreeAsync();
        Assert.Equal(["web", "db"], tree.RootConnections.Select(c => c.Name));
    }

    [Fact]
    public async Task Nothing_drops_on_itself_and_a_folder_never_into_itself()
    {
        var servers = await _connections.CreateFolderAsync("Servers", null);
        await _connections.CreateFolderAsync("Linux", servers);
        await _connections.AddConnectionAsync(NewConnection("db", servers));
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();

        Assert.True(MainWindowViewModel.CanDrop(Find("Servers"), null));
        Assert.False(MainWindowViewModel.CanDrop(Find("web"), Find("web")));
        Assert.True(MainWindowViewModel.CanDrop(Find("web"), Find("Servers")));
        Assert.False(MainWindowViewModel.CanDrop(Find("Servers"), Find("Linux")));
        Assert.False(MainWindowViewModel.CanDrop(Find("Servers"), Find("db")));
        Assert.False(MainWindowViewModel.CanDrop([Find("web"), Find("Servers")], Find("Linux")));
        Assert.True(MainWindowViewModel.CanDrop([Find("web"), Find("db")], Find("Linux")));
    }

    // The top of a folder row puts dragged folders just above it; connections
    // always go into it (2026-11-05)
    [Fact]
    public async Task Dropping_on_the_top_of_a_folder_row_reorders_folders()
    {
        var work = await _connections.CreateFolderAsync("Work", null);
        await _connections.CreateFolderAsync("Alpha", work);
        await _connections.CreateFolderAsync("Beta", work);
        await _connections.CreateFolderAsync("Home", null);
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();

        Assert.Equal(DropPlace.Before, MainWindowViewModel.PlaceFor([Find("Home")], Find("Alpha"), topOfRow: true));
        Assert.Equal(DropPlace.Into, MainWindowViewModel.PlaceFor([Find("Home")], Find("Alpha"), topOfRow: false));
        Assert.Equal(DropPlace.Into, MainWindowViewModel.PlaceFor([Find("web")], Find("Alpha"), topOfRow: true));

        await _vm.MoveAsync([Find("Home")], Find("Beta"), DropPlace.Before);

        var tree = await _connections.GetTreeAsync();
        Assert.Equal(["Alpha", "Home", "Beta"], tree.Folders.Single().Folders.Select(f => f.Folder.Name));
        Assert.Equal("Moved 'Home' to 'Work'.", _vm.StatusMessage);
    }

    [Fact]
    public async Task Dragging_a_folder_moves_it_with_everything_inside()
    {
        var servers = await _connections.CreateFolderAsync("Servers", null);
        await _connections.CreateFolderAsync("Work", null);
        await _connections.AddConnectionAsync(NewConnection("db", servers));
        await _vm.ReloadTreeAsync();

        await _vm.MoveAsync(Find("Servers"), Find("Work"));

        var work = Assert.Single((await _connections.GetTreeAsync()).Folders);
        Assert.Equal("Servers", Assert.Single(work.Folders).Folder.Name);
        Assert.Equal("db", Assert.Single(work.Folders[0].Connections).Name);
        Assert.Equal("Moved 'Servers' to 'Work'.", _vm.StatusMessage);
    }

    // Several selected (Ctrl+click, Shift+click): single-item commands stand down,
    // and the selection moves as one
    [Fact]
    public async Task Several_selected_turn_off_single_item_commands_and_move_together()
    {
        var work = await _connections.CreateFolderAsync("Work", null);
        await _connections.AddConnectionAsync(NewConnection("a"));
        await _connections.AddConnectionAsync(NewConnection("b"));
        await _connections.AddConnectionAsync(NewConnection("c"));
        await _vm.ReloadTreeAsync();

        _vm.SelectedItem = Find("c");
        _vm.SetSelection([Find("c"), Find("a")]);

        Assert.True(_vm.IsSeveralSelected);
        Assert.False(_vm.IsConnectionSelected);
        Assert.False(_vm.EditConnectionCommand.CanExecute(null));
        Assert.False(_vm.DeleteSelectedCommand.CanExecute(null));
        Assert.True(_vm.MoveToFolderCommand.CanExecute(null));
        Assert.Equal(["a", "c"], _vm.SelectedItems.Select(i => i.Name)); // in tree order
        Assert.Equal(["a", "c"], _vm.DragItems(Find("a")).Select(i => i.Name));
        Assert.Equal(["b"], _vm.DragItems(Find("b")).Select(i => i.Name));

        await _vm.MoveAsync(_vm.DragItems(Find("a")), Find("Work"));

        var tree = await _connections.GetTreeAsync();
        Assert.Equal(["a", "c"], tree.Folders[0].Connections.Select(c => c.Name));
        Assert.Equal(["b"], tree.RootConnections.Select(c => c.Name));
        Assert.Equal("Moved 2 items to 'Work'.", _vm.StatusMessage);
    }

    [Fact]
    public async Task Move_to_folder_offers_every_folder_but_the_moving_ones_and_moves_there()
    {
        var servers = await _connections.CreateFolderAsync("Servers", null);
        await _connections.CreateFolderAsync("Linux", servers);
        var work = await _connections.CreateFolderAsync("Work", null);
        await _connections.CreateFolderAsync("CMAS", work);
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("Servers");
        _vm.SetSelection([Find("Servers"), Find("web")]);
        _dialogs.FolderChoiceAnswer = choices => choices.Single(c => c.Label == "Work / CMAS");

        await _vm.MoveToFolderCommand.ExecuteAsync(null);

        Assert.Equal(["(Top level)", "Work", "Work / CMAS"], _dialogs.LastFolderChoices!.Select(c => c.Label));
        Assert.Equal("Move 2 items to:", _dialogs.LastFolderPrompt);
        var cmas = (await _connections.GetTreeAsync()).Folders.Single().Folders.Single();
        Assert.Equal("Servers", Assert.Single(cmas.Folders).Folder.Name);
        Assert.Equal("web", Assert.Single(cmas.Connections).Name);
        Assert.Equal("Moved 2 items to 'Work / CMAS'.", _vm.StatusMessage);
    }

    [Fact]
    public async Task Move_to_folder_cancelled_changes_nothing()
    {
        await _connections.CreateFolderAsync("Work", null);
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        _dialogs.FolderChoiceAnswer = _ => null;

        await _vm.MoveToFolderCommand.ExecuteAsync(null);

        Assert.Equal(["web"], (await _connections.GetTreeAsync()).RootConnections.Select(c => c.Name));
    }

    [Fact]
    public async Task Open_folders_stay_open_at_any_depth_after_a_reload()
    {
        var parent = await _connections.CreateFolderAsync("Servers", null);
        await _connections.CreateFolderAsync("Linux", parent);
        await _vm.ReloadTreeAsync();
        Find("Servers").IsExpanded = true;
        Find("Linux").IsExpanded = true;

        await _vm.ReloadTreeAsync();

        Assert.True(Find("Servers").IsExpanded);
        Assert.True(Find("Linux").IsExpanded);
    }

    [Fact]
    public async Task Connect_opens_a_session_for_the_selected_connection()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");

        await _vm.ConnectCommand.ExecuteAsync(null);

        var session = Assert.Single(_sessions.Sessions);
        Assert.Equal("web", session.Title);
        Assert.Same(session, _sessions.ActiveSession);
        Assert.True(session.IsConnected);
        Assert.Contains("Connected to 'web'", _vm.StatusMessage);
    }

    [Fact]
    public async Task The_status_bar_follows_the_tab_in_front()
    {
        // NewConnection makes the host name + ".example"
        await _connections.AddConnectionAsync(NewConnection("failing-box", protocol: "VNC"));
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("failing-box");
        await _vm.ConnectCommand.ExecuteAsync(null);
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);
        Assert.Equal("Connected to 'web'.", _vm.StatusMessage);

        _sessions.ActiveSession = _sessions.Sessions.Single(s => s.Title == "failing-box");
        Assert.Equal("'failing-box' is not connected: Host unreachable", _vm.StatusMessage);

        _sessions.ActiveSession = _sessions.Sessions.Single(s => s.Title == "web");
        Assert.Equal("Connected to 'web'.", _vm.StatusMessage);
    }

    [Fact]
    public async Task A_session_dropped_while_in_front_is_reported_in_the_status_bar()
    {
        await _connections.AddConnectionAsync(NewConnection("droppable", protocol: "RDP"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("droppable");
        await _vm.ConnectCommand.ExecuteAsync(null);
        Assert.Equal("Connected to 'droppable'.", _vm.StatusMessage);

        ((DroppableSession)_sessions.ActiveSession!).Drop("The server closed the connection.");

        Assert.Equal("'droppable' is not connected: The server closed the connection.", _vm.StatusMessage);
    }

    [Fact]
    public async Task Connecting_to_an_open_rdp_connection_switches_to_its_tab()
    {
        await _connections.AddConnectionAsync(NewConnection("web", protocol: "RDP"));
        await _connections.AddConnectionAsync(NewConnection("db"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);
        _vm.SelectedItem = Find("db");
        await _vm.ConnectCommand.ExecuteAsync(null);

        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal(2, _sessions.Sessions.Count);
        Assert.Equal("web", _sessions.ActiveSession?.Title);
    }

    [Fact]
    public async Task Connecting_to_an_open_ssh_connection_opens_another_and_list_disconnect_ends_them_all()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");

        await _vm.ConnectCommand.ExecuteAsync(null);
        await _vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal(["web", "web (2)"], _sessions.Sessions.Select(s => s.Title));
        Assert.True(_vm.DisconnectSelectedCommand.CanExecute(null));

        var opened = _sessions.Sessions.ToList();

        await _vm.DisconnectSelectedCommand.ExecuteAsync(null);

        Assert.Empty(_sessions.Sessions);
        Assert.All(opened, s => Assert.Equal(SessionState.Disconnected, s.State));
        Assert.False(_vm.DisconnectSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task Another_connection_opens_while_one_is_still_trying_and_closing_that_one_stops_it()
    {
        await _connections.AddConnectionAsync(NewConnection("unreachable"));
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("unreachable");
        var trying = _vm.ConnectCommand.ExecuteAsync(null);
        var down = _sessions.ActiveSession!;
        Assert.True(down.IsBusy);

        _vm.SelectedItem = Find("web");
        Assert.True(_vm.ConnectCommand.CanExecute(null));
        await _vm.ConnectCommand.ExecuteAsync(null);
        Assert.True(_sessions.ActiveSession!.IsConnected);

        await _vm.CloseSessionCommand.ExecuteAsync(down);
        await trying.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Disconnected, down.State);
        Assert.DoesNotContain(down, _sessions.Sessions);
    }

    [Fact]
    public async Task The_editor_starts_from_the_connection_as_saved_now_not_the_lists_copy()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        // A session remembers a font size; the list's copy does not know
        var saved = (await _connections.GetConnectionAsync(_vm.SelectedItem!.Connection!.Id))!;
        saved.TerminalFontSize = 18;
        await _connections.SetAppearanceAsync(saved);

        await _vm.EditConnectionCommand.ExecuteAsync(null);

        Assert.Equal(18, _dialogs.LastEdited?.TerminalFontSize);
    }

    [Fact]
    public async Task Edit_connection_from_a_session_edits_that_sessions_connection_and_reaches_it()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);
        var session = Assert.Single(_sessions.Sessions);
        _vm.SelectedItem = null;
        var edited = (await _connections.GetConnectionAsync(session.Connection.Id))!;
        edited.TerminalFontSize = 20;
        _dialogs.EditorResult = edited;

        await _vm.EditSessionConnectionCommand.ExecuteAsync(session);

        Assert.Equal(session.Connection.Id, _dialogs.LastEdited?.Id);
        Assert.Equal(20, session.Appearance.TerminalFontSize);
    }

    [Fact]
    public async Task Disconnect_closes_the_session_in_front_and_its_tab()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        Assert.False(_vm.DisconnectCommand.CanExecute(null));

        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);
        var session = Assert.Single(_sessions.Sessions);
        Assert.True(_vm.DisconnectCommand.CanExecute(null));
        Assert.True(_vm.DisconnectSelectedCommand.CanExecute(null));

        await _vm.DisconnectCommand.ExecuteAsync(null);

        Assert.Empty(_sessions.Sessions);
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.False(_vm.DisconnectCommand.CanExecute(null));
        Assert.False(_vm.DisconnectSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task Closing_a_tab_disconnects_and_removes_it()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);
        var session = Assert.Single(_sessions.Sessions);

        await _vm.CloseSessionCommand.ExecuteAsync(session);

        Assert.Empty(_sessions.Sessions);
        Assert.Null(_sessions.ActiveSession);
        Assert.Equal(SessionState.Disconnected, session.State);
    }

    [Fact]
    public async Task Full_screen_pops_the_session_out_full_screen_and_leaving_it_puts_it_back_in_its_tab()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _connections.AddConnectionAsync(NewConnection("db"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);
        var web = _sessions.ActiveSession!;
        _vm.SelectedItem = Find("db");
        await _vm.ConnectCommand.ExecuteAsync(null);

        _vm.ToggleFullScreenCommand.Execute(web);

        var window = Assert.Single(_windows.Opened);
        Assert.Same(web, window.Session);
        Assert.True(window.IsFullScreen);
        Assert.Equal([web], _sessions.PoppedOut);
        Assert.True(web.IsConnected);

        window.ToggleFullScreenCommand.Execute(null);

        Assert.Empty(_sessions.PoppedOut);
        Assert.Contains(web, _sessions.Sessions);
        Assert.Same(web, _sessions.ActiveSession);
        Assert.Equal([web], _windows.Closed);
    }

    [Fact]
    public async Task Full_screen_without_a_session_given_takes_the_one_in_front_and_needs_one()
    {
        _vm.ToggleFullScreenCommand.Execute(null);
        Assert.Empty(_windows.Opened);

        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);
        var web = _sessions.ActiveSession;

        _vm.ToggleFullScreenCommand.Execute(null);

        Assert.Same(web, Assert.Single(_windows.Opened).Session);
    }

    [Fact]
    public async Task A_popped_out_window_leaving_full_screen_stays_a_window()
    {
        var web = await PopOutWebAsync();
        var window = Assert.Single(_windows.Opened);

        window.ToggleFullScreenCommand.Execute(null);
        window.ToggleFullScreenCommand.Execute(null);

        Assert.False(window.IsFullScreen);
        Assert.Equal([web], _sessions.PoppedOut);
        Assert.Empty(_windows.Closed);
    }

    [Fact]
    public async Task Disconnect_from_a_tab_menu_closes_that_tab_not_the_one_in_front()
    {
        await _connections.AddConnectionAsync(NewConnection("web"));
        await _connections.AddConnectionAsync(NewConnection("db"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);
        var web = _sessions.ActiveSession!;
        _vm.SelectedItem = Find("db");
        await _vm.ConnectCommand.ExecuteAsync(null);
        var db = _sessions.ActiveSession!;

        await _vm.CloseSessionCommand.ExecuteAsync(web);

        Assert.Equal(SessionState.Disconnected, web.State);
        Assert.Equal([db], _sessions.Sessions);
        Assert.True(db.IsConnected);
    }

    [Fact]
    public async Task Exit_asks_first_while_sessions_are_connected()
    {
        Assert.True(await _vm.ConfirmExitAsync());

        await _connections.AddConnectionAsync(NewConnection("web"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);

        _dialogs.ConfirmAnswer = false;
        Assert.False(await _vm.ConfirmExitAsync());
        Assert.Single(_sessions.Sessions);

        _dialogs.ConfirmAnswer = true;
        Assert.True(await _vm.ConfirmExitAsync());
        Assert.Empty(_sessions.Sessions);
    }

    // Connects "web" and pops it out, leaving "db" in a tab
    private async Task<Session> PopOutWebAsync()
    {
        await _connections.AddConnectionAsync(NewConnection("web", protocol: "RDP"));
        await _connections.AddConnectionAsync(NewConnection("db"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);
        var web = _sessions.ActiveSession!;
        _vm.SelectedItem = Find("db");
        await _vm.ConnectCommand.ExecuteAsync(null);

        _vm.PopOutCommand.Execute(web);
        return web;
    }

    [Fact]
    public async Task Pop_out_moves_the_session_into_its_own_window_and_keeps_it_running()
    {
        var web = await PopOutWebAsync();

        Assert.Equal(["db"], _sessions.Sessions.Select(s => s.Title));
        Assert.Same(web, Assert.Single(_sessions.PoppedOut));
        Assert.Same(web, Assert.Single(_windows.Opened).Session);
        Assert.True(web.IsConnected);
        Assert.False(_windows.Opened[0].IsFullScreen);
    }

    [Fact]
    public async Task Dock_puts_the_session_back_in_a_tab_in_front_and_closes_its_window()
    {
        var web = await PopOutWebAsync();

        _vm.DockCommand.Execute(web);

        Assert.Equal(["db", "web"], _sessions.Sessions.Select(s => s.Title));
        Assert.Same(web, _sessions.ActiveSession);
        Assert.Empty(_sessions.PoppedOut);
        Assert.Equal([web], _windows.Closed);
        Assert.True(web.IsConnected);
    }

    // Persistence (appearance.md): how each connection was last shown

    private async Task<Connection> SavedAsync(Session session) => (await _connections.GetConnectionAsync(session.Connection.Id))!;

    [Fact]
    public async Task Popping_out_and_docking_are_remembered_for_the_connection()
    {
        var web = await PopOutWebAsync();
        Assert.Equal(MainWindowViewModel.WindowView, (await SavedAsync(web)).LastView);

        _vm.DockCommand.Execute(web);
        await Task.Yield();

        Assert.Null((await SavedAsync(web)).LastView);
    }

    [Fact]
    public async Task A_connection_last_shown_in_its_own_window_opens_there_again_at_its_place()
    {
        var web = await PopOutWebAsync();
        Assert.Single(_windows.Opened).WindowClosed(new WindowPlace(100, 200, 900, 600));
        await Task.Yield();
        Assert.DoesNotContain(web, _sessions.All);

        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);

        var reopened = _windows.Opened[^1];
        Assert.Contains(reopened.Session, _sessions.PoppedOut);
        Assert.Equal(new WindowPlace(100, 200, 900, 600), reopened.StartPlace);
    }

    [Fact]
    public async Task A_connection_last_shown_full_screen_opens_full_screen()
    {
        await _connections.AddConnectionAsync(NewConnection("web", protocol: "RDP"));
        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);
        var web = _sessions.ActiveSession!;
        _vm.ToggleFullScreenCommand.Execute(web);
        await _vm.CloseSessionCommand.ExecuteAsync(web);
        await Task.Yield();
        Assert.Equal(MainWindowViewModel.FullScreenView, (await SavedAsync(web)).LastView);

        await _vm.ReloadTreeAsync();
        _vm.SelectedItem = Find("web");
        await _vm.ConnectCommand.ExecuteAsync(null);

        Assert.True(_windows.Opened[^1].IsFullScreen);
    }

    [Fact]
    public async Task Open_folders_are_remembered_for_the_next_start()
    {
        using var fresh = new TestDatabase(fresh: true);
        _dialogs.NewMasterPassword = "secret";
        var first = CreateViewModel(fresh);
        Assert.True(await first.StartAsync());
        var connections = new ConnectionService(fresh);
        var open = await connections.CreateFolderAsync("Office", null);
        var closed = await connections.CreateFolderAsync("Lab", null);
        await connections.AddConnectionAsync(NewConnection("web", open));
        await first.ReloadTreeAsync();
        first.ConnectionTreeItems.Single(i => i.FolderId == open).IsExpanded = true;
        first.SaveLayout();

        var next = CreateViewModel(fresh);
        Assert.True(await next.StartAsync());

        Assert.True(next.ConnectionTreeItems.Single(i => i.FolderId == open).IsExpanded);
        Assert.False(next.ConnectionTreeItems.Single(i => i.FolderId == closed).IsExpanded);
    }

    // Sessions open at exit are offered at the next start, once
    private async Task<(TestDatabase Db, ConnectionService Connections)> ClosedWithSessionsOpenAsync(params string[] names)
    {
        var fresh = new TestDatabase(fresh: true);
        _dialogs.NewMasterPassword = "secret";
        var first = CreateViewModel(fresh);
        Assert.True(await first.StartAsync());
        var connections = new ConnectionService(fresh);
        foreach (var name in names)
            await connections.AddConnectionAsync(NewConnection(name, protocol: "RDP"));
        await first.ReloadTreeAsync();
        foreach (var name in names)
        {
            first.SelectedItem = first.ConnectionTreeItems.Single(i => i.Name == name);
            await first.ConnectCommand.ExecuteAsync(null);
        }
        Assert.True(await first.ConfirmExitAsync());
        return (fresh, connections);
    }

    [Fact]
    public async Task Sessions_open_at_exit_are_offered_at_the_next_start_and_reopened_on_yes()
    {
        var (fresh, _) = await ClosedWithSessionsOpenAsync("web", "db");
        using var _1 = fresh;
        var sessions = new SessionManager(new TestSessionFactory());

        var next = new MainWindowViewModel(new ConnectionService(fresh), new SettingsService(fresh),
            new VaultStore(fresh, _vault, fresh.File), _dialogs, sessions, _links, new BackupService(fresh.File),
            new ImportService(fresh, _vault, fresh.File), new RdmImportService(fresh, _vault), _log, _windows, _lifetime, _places, _keyboard);
        _dialogs.ConfirmAnswer = true;
        Assert.True(await next.StartAsync());
        await Task.Yield();

        Assert.Contains("web, db", _dialogs.LastConfirmMessage);
        Assert.Equal(["web", "db"], sessions.Sessions.Select(s => s.Title));
    }

    [Fact]
    public async Task No_reopens_nothing_and_the_offer_is_not_made_twice()
    {
        var (fresh, _) = await ClosedWithSessionsOpenAsync("web");
        using var _1 = fresh;
        _dialogs.ConfirmAnswer = false;
        var next = CreateViewModel(fresh);
        Assert.True(await next.StartAsync());
        var asked = _dialogs.ConfirmCount;

        var again = CreateViewModel(fresh);
        Assert.True(await again.StartAsync());

        Assert.Equal(asked, _dialogs.ConfirmCount);
    }

    [Fact]
    public void The_main_windows_place_is_kept_between_runs()
    {
        _vm.SaveMainWindowPlace(new WindowPlace(50, 60, 1400, 900, Maximized: true));

        Assert.Equal(new WindowPlace(50, 60, 1400, 900, true), _vm.MainWindowPlace);
    }

    [Fact]
    public async Task Closing_a_popped_out_window_closes_its_session()
    {
        var web = await PopOutWebAsync();
        var window = Assert.Single(_windows.Opened);

        window.WindowClosed(new WindowPlace(10, 20, 900, 600));
        await Task.Yield();

        Assert.Empty(_sessions.PoppedOut);
        Assert.Equal(SessionState.Disconnected, web.State);
        Assert.Single(_sessions.Sessions);
    }

    [Fact]
    public async Task Connecting_to_a_popped_out_connection_brings_its_window_forward()
    {
        var web = await PopOutWebAsync();
        _vm.SelectedItem = Find("web");

        await _vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal([web], _windows.Activated);
        Assert.Equal("db", _sessions.ActiveSession?.Title);
        Assert.Single(_sessions.Sessions);
    }

    [Fact]
    public async Task Exit_counts_and_closes_popped_out_sessions()
    {
        var web = await PopOutWebAsync();

        Assert.True(await _vm.ConfirmExitAsync());

        Assert.Contains("2 sessions", _dialogs.LastConfirmMessage);
        Assert.Empty(_sessions.Sessions);
        Assert.Empty(_sessions.PoppedOut);
        Assert.Equal([web], _windows.Closed);
    }

    [Fact]
    public async Task Send_keys_goes_to_a_connected_session_that_takes_them()
    {
        var session = new KeySession(NewConnection("win"));

        _vm.SendKeys(session, KeyCombination.CtrlAltDel);
        Assert.Empty(session.Sent);

        await session.ConnectAsync(TestContext.Current.CancellationToken);
        _vm.SendKeys(session, KeyCombination.CtrlAltDel);

        Assert.Equal([KeyCombination.CtrlAltDel], session.Sent);
        Assert.Equal("Sent Ctrl+Alt+Del to 'win'.", _vm.StatusMessage);
    }

    [Fact]
    public async Task Filter_shows_matching_connections_by_name_or_host_with_their_folders_open()
    {
        var servers = await _connections.CreateFolderAsync("Servers", null);
        var linux = await _connections.CreateFolderAsync("Linux", servers);
        await _connections.CreateFolderAsync("Empty", null);
        await _connections.AddConnectionAsync(NewConnection("web", linux));
        await _connections.AddConnectionAsync(NewConnection("db", servers));
        var router = NewConnection("router");
        router.Host = "10.0.0.1";
        await _connections.AddConnectionAsync(router);
        await _vm.ReloadTreeAsync();

        _vm.FilterText = "WEB";

        var top = Assert.Single(_vm.ConnectionTreeItems);
        Assert.Equal("Servers", top.Name);
        Assert.True(top.IsExpanded);
        Assert.True(Find("Linux").IsExpanded);
        Assert.NotNull(Find(_vm.ConnectionTreeItems, "web"));
        Assert.Null(Find(_vm.ConnectionTreeItems, "db"));

        _vm.FilterText = "10.0";

        Assert.Equal("router", Assert.Single(_vm.ConnectionTreeItems).Name);
    }

    [Fact]
    public async Task Clearing_the_filter_restores_the_whole_tree_and_the_folders_the_user_had_open()
    {
        var servers = await _connections.CreateFolderAsync("Servers", null);
        var linux = await _connections.CreateFolderAsync("Linux", servers);
        await _connections.AddConnectionAsync(NewConnection("web", linux));
        await _connections.AddConnectionAsync(NewConnection("db"));
        await _vm.ReloadTreeAsync();
        Find("Servers").IsExpanded = true;

        _vm.FilterText = "web";
        await _vm.ReloadTreeAsync();
        _vm.ClearFilterCommand.Execute(null);

        Assert.Equal(string.Empty, _vm.FilterText);
        Assert.Equal(2, _vm.ConnectionTreeItems.Count);
        Assert.True(Find("Servers").IsExpanded);
        Assert.False(Find("Linux").IsExpanded);
    }

    [Fact]
    public async Task Settings_show_the_current_log_settings_and_apply_what_is_saved()
    {
        _dialogs.SettingsResult = new AppSettings(LogDetail.Detailed, 30);

        await _vm.OpenSettingsCommand.ExecuteAsync(null);

        Assert.Equal(new AppSettings(LogDetail.Info, 14), _dialogs.LastSettings);
        Assert.Equal(LogDetail.Detailed, _log.Level);
        Assert.Equal(30, _log.DaysKept);
        Assert.Equal(0, _lifetime.Restarts);
    }

    [Fact]
    public async Task The_command_key_chosen_in_settings_is_applied_and_shown()
    {
        _dialogs.SettingsResult = new AppSettings(LogDetail.Info, 14, CommandKey.Control);

        await _vm.OpenSettingsCommand.ExecuteAsync(null);

        Assert.Equal(CommandKey.Control, _keyboard.CommandKey);
        Assert.Contains("Cmd sent as Ctrl", _vm.StatusMessage);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Unavailable_system_keys_are_told_and_dont_show_again_is_remembered(bool ticked, bool stillShown)
    {
        _dialogs.NoticeDontShowAgain = ticked;

        _keyboard.RaiseUnavailable("keys stay here");

        Assert.Equal(["keys stay here"], _dialogs.Notices);
        Assert.Equal(stillShown, _keyboard.ShowSystemKeysNotice);
    }

    [Fact]
    public void Unavailable_system_keys_are_not_told_once_the_user_said_not_to()
    {
        _keyboard.SetShowSystemKeysNotice(false);

        _keyboard.RaiseUnavailable("keys stay here");

        Assert.Empty(_dialogs.Notices);
    }

    [Fact]
    public async Task The_notice_is_turned_back_on_in_settings()
    {
        _keyboard.SetShowSystemKeysNotice(false);
        _dialogs.SettingsResult = new AppSettings(LogDetail.Info, 14, CommandKey.WindowsKey, ShowSystemKeysNotice: true);

        await _vm.OpenSettingsCommand.ExecuteAsync(null);

        Assert.False(_dialogs.LastSettings!.ShowSystemKeysNotice);
        Assert.True(_keyboard.ShowSystemKeysNotice);
    }

    [Fact]
    public async Task Cancelling_settings_changes_nothing()
    {
        _dialogs.SettingsResult = null;

        await _vm.OpenSettingsCommand.ExecuteAsync(null);

        Assert.Equal(LogDetail.Info, _log.Level);
        Assert.Equal(14, _log.DaysKept);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task A_new_day_count_asks_to_restart_while_ironrdps_log_runs_on_the_old_one(bool answer, int restarts)
    {
        _log.IronRdpLogRunning = true;
        _dialogs.ConfirmAnswer = answer;
        _dialogs.SettingsResult = new AppSettings(LogDetail.Info, 0);

        await _vm.OpenSettingsCommand.ExecuteAsync(null);

        Assert.Equal(0, _log.DaysKept);
        Assert.Contains("Restart Converge now?", _dialogs.LastConfirmMessage);
        Assert.Equal(restarts, _lifetime.Restarts);
    }

    [Fact]
    public async Task Choosing_off_in_settings_asks_about_the_existing_logs()
    {
        _dialogs.SettingsResult = new AppSettings(LogDetail.Off, 14);

        await _vm.OpenSettingsCommand.ExecuteAsync(null);

        Assert.Equal(LogDetail.Off, _log.Level);
        Assert.Contains("Delete the existing log files", _dialogs.LastConfirmMessage);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task Turning_the_log_off_asks_whether_to_delete_the_existing_logs(bool answer, int deleted)
    {
        _dialogs.ConfirmAnswer = answer;

        await _vm.TurnLogOffAsync();

        Assert.Equal(LogDetail.Off, _log.Level);
        Assert.Contains("Delete the existing log files", _dialogs.LastConfirmMessage);
        Assert.Equal(deleted, _log.Deleted);
    }

    [Fact]
    public async Task Turning_the_log_off_says_when_ironrdps_log_runs_on_until_a_restart()
    {
        _log.IronRdpLogRunning = true;

        await _vm.TurnLogOffAsync();

        Assert.Contains("until Converge is restarted", _dialogs.LastConfirmMessage);
    }

    [Fact]
    public async Task Open_log_folder_asks_the_log_settings()
    {
        await _vm.OpenLogFolderCommand.ExecuteAsync(null);

        Assert.Equal(1, _log.FolderOpened);
    }

    private sealed class FakePlaces : IWindowPlaces
    {
        public WindowPlace? MainWindow { get; private set; }

        public void SaveMainWindow(WindowPlace place) => MainWindow = place;
    }

    private sealed class FakeLifetime : IAppLifetime
    {
        public int Restarts { get; private set; }

        public void Restart() => Restarts++;
    }

    private sealed class FakeKeyboardSettings : IKeyboardSettings
    {
        public CommandKey CommandKey { get; private set; } = CommandKey.WindowsKey;

        public void SetCommandKey(CommandKey key) => CommandKey = key;

        public bool ShowSystemKeysNotice { get; private set; } = true;

        public void SetShowSystemKeysNotice(bool show) => ShowSystemKeysNotice = show;

        public event Action<string>? SystemKeysUnavailable;

        public void RaiseUnavailable(string message) => SystemKeysUnavailable?.Invoke(message);
    }

    private sealed class FakeLogSettings : ILogSettings
    {
        public LogDetail Level { get; private set; } = LogDetail.Info;
        public int FolderOpened { get; private set; }

        public void SetLevel(LogDetail level) => Level = level;

        public int DaysKept { get; private set; } = 14;

        public bool SetDaysKept(int days)
        {
            DaysKept = days;
            return IronRdpLogRunning;
        }

        public bool IronRdpLogRunning { get; set; }

        public int Deleted { get; private set; }

        public int DeleteLogs()
        {
            Deleted++;
            return 0;
        }

        public Task OpenFolderAsync()
        {
            FolderOpened++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeWindows : ISessionWindows
    {
        public List<SessionWindowViewModel> Opened { get; } = [];
        public List<Session> Closed { get; } = [];
        public List<Session> Activated { get; } = [];

        public void Open(SessionWindowViewModel window) => Opened.Add(window);
        public void Close(Session session) => Closed.Add(session);
        public void Activate(Session session) => Activated.Add(session);
        public List<ConnectionInfoViewModel> Info { get; } = [];
        public void ShowConnectionInfo(ConnectionInfoViewModel info) => Info.Add(info);
    }

    private sealed class FakeLinks : ILinkOpener
    {
        public List<string> Opened { get; } = [];

        public Task OpenAsync(string url)
        {
            Opened.Add(url);
            return Task.CompletedTask;
        }
    }

    // Answers every dialog from preset values and records what was asked.
    private sealed class FakeDialogs : IDialogService
    {
        public bool ConfirmAnswer { get; set; } = true;
        public int ConfirmCount { get; private set; }
        public string? LastConfirmMessage { get; private set; }
        public string? PromptAnswer { get; set; }
        public Connection? EditorResult { get; set; }
        public string? NewMasterPassword { get; set; }

        // Answered first, in order, before ConfirmAnswer
        public Queue<bool> ConfirmAnswers { get; } = new();
        public List<string> ConfirmMessages { get; } = [];
        public ConfirmButtons? LastConfirmButtons { get; private set; }
        public Task<bool> ConfirmAsync(string message, ConfirmButtons? buttons = null)
        {
            ConfirmCount++;
            LastConfirmMessage = message;
            LastConfirmButtons = buttons;
            ConfirmMessages.Add(message);
            return Task.FromResult(ConfirmAnswers.TryDequeue(out var answer) ? answer : ConfirmAnswer);
        }

        public string? LastMessageTitle { get; private set; }
        public Task ShowMessageAsync(string message, string title = "Notice")
        {
            LastMessageTitle = title;
            Messages.Add(message);
            return Task.CompletedTask;
        }

        public List<string> Notices { get; } = [];
        public bool NoticeDontShowAgain { get; set; }
        public Task<bool> ShowNoticeAsync(string title, string message)
        {
            Notices.Add(message);
            return Task.FromResult(NoticeDontShowAgain);
        }
        public string? LastPromptInitialText { get; private set; }
        public string? LastPrompt { get; private set; }
        public Task<string?> PromptAsync(string title, string prompt, string initialText = "")
        {
            LastPrompt = prompt;
            LastPromptInitialText = initialText;
            return Task.FromResult(PromptAnswer);
        }
        public Connection? LastEdited { get; private set; }
        public Task<Connection?> EditConnectionAsync(Connection? connection)
        {
            LastEdited = connection;
            return Task.FromResult(EditorResult);
        }

        public AppSettings? SettingsResult { get; set; }
        public AppSettings? LastSettings { get; private set; }

        public Task<AppSettings?> EditSettingsAsync(AppSettings current)
        {
            LastSettings = current;
            return Task.FromResult(SettingsResult);
        }
        public Task<string?> CreateMasterPasswordAsync() => Task.FromResult(NewMasterPassword);
        public Task<bool> UnlockVaultAsync() => Task.FromResult(true);
        public Task<bool> ChangeMasterPasswordAsync() => Task.FromResult(true);
        public string? PasswordAnswer { get; set; }
        public List<string> PasswordPrompts { get; } = [];
        public Task<string?> PromptPasswordAsync(string title, string prompt)
        {
            PasswordPrompts.Add(prompt);
            var answer = PasswordAnswer;
            PasswordAnswer = NextPasswordAnswer;
            return Task.FromResult(answer);
        }
        // Answered to the prompt after the first, so a retry can be tested
        public string? NextPasswordAnswer { get; set; }
        public Task<Converge.Sessions.PasswordReply?> PromptConnectionPasswordAsync(string title, string prompt) =>
            Task.FromResult<Converge.Sessions.PasswordReply?>(null);

        public string? SaveFileAnswer { get; set; }
        public string? LastSaveStartFolder { get; private set; }
        public string? LastSuggestedName { get; private set; }
        public Task<string?> PickSaveFileAsync(string title, string suggestedName, string? startFolder, string fileTypeName, string pattern)
        {
            LastSaveStartFolder = startFolder;
            LastSuggestedName = suggestedName;
            return Task.FromResult(SaveFileAnswer);
        }

        public string? OpenFileAnswer { get; set; }
        // Answered first, in order, before OpenFileAnswer
        public Queue<string?> OpenFileAnswers { get; } = new();
        public Task<string?> PickOpenFileAsync(string title, string? startFolder, string fileTypeName, string[] patterns) =>
            Task.FromResult(OpenFileAnswers.TryDequeue(out var answer) ? answer : OpenFileAnswer);

        public Func<IReadOnlyList<FolderChoice>, FolderChoice?> FolderChoiceAnswer { get; set; } = _ => null;
        public IReadOnlyList<FolderChoice>? LastFolderChoices { get; private set; }
        public string? LastFolderPrompt { get; private set; }
        public Task<FolderChoice?> PickTargetFolderAsync(string prompt, IReadOnlyList<FolderChoice> folders)
        {
            LastFolderPrompt = prompt;
            LastFolderChoices = folders;
            return Task.FromResult(FolderChoiceAnswer(folders));
        }

        public string? FolderAnswer { get; set; }
        public Task<string?> PickFolderAsync(string title, string? startFolder) => Task.FromResult(FolderAnswer);

        public List<string> Messages { get; } = [];

        public int AboutShown { get; private set; }
        public Task ShowAboutAsync()
        {
            AboutShown++;
            return Task.CompletedTask;
        }
    }
}
