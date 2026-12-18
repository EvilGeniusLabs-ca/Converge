using Converge.Data;
using Converge.Data.Services;
using Converge.Sessions;

namespace Converge.Tests;

public sealed class ConnectionServiceTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly ConnectionService _service;

    public ConnectionServiceTests() => _service = new ConnectionService(_database);

    public void Dispose() => _database.Dispose();

    private static Connection NewConnection(string name, int? folderId = null) => new()
    {
        Name = name,
        Host = name + ".example",
        Port = 22,
        Protocol = "SSH",
        AuthType = "Password",
        FolderId = folderId
    };

    private async Task<List<string>> NamesInAsync(int? folderId)
    {
        var tree = await _service.GetTreeAsync();
        if (folderId is null)
            return tree.RootConnections.Select(c => c.Name).ToList();
        return Find(tree.Folders, folderId.Value)!.Connections.Select(c => c.Name).ToList();
    }

    private static FolderNode? Find(IEnumerable<FolderNode> nodes, int id)
    {
        foreach (var node in nodes)
        {
            if (node.Folder.Id == id) return node;
            var inner = Find(node.Folders, id);
            if (inner is not null) return inner;
        }
        return null;
    }

    [Fact]
    public async Task An_empty_database_gives_an_empty_tree()
    {
        Assert.True((await _service.GetTreeAsync()).IsEmpty);
    }

    [Fact]
    public async Task New_connections_are_added_at_the_end_of_their_folder()
    {
        var folder = await _service.CreateFolderAsync("Servers", null);
        await _service.AddConnectionAsync(NewConnection("a", folder));
        await _service.AddConnectionAsync(NewConnection("b", folder));
        await _service.AddConnectionAsync(NewConnection("root"));

        Assert.Equal(["a", "b"], await NamesInAsync(folder));
        Assert.Equal(["root"], await NamesInAsync(null));
    }

    [Fact]
    public async Task The_tree_nests_folders_inside_folders()
    {
        var outer = await _service.CreateFolderAsync("Outer", null);
        var inner = await _service.CreateFolderAsync("Inner", outer);
        await _service.AddConnectionAsync(NewConnection("deep", inner));

        var tree = await _service.GetTreeAsync();

        var outerNode = Assert.Single(tree.Folders);
        var innerNode = Assert.Single(outerNode.Folders);
        Assert.Equal("Inner", innerNode.Folder.Name);
        Assert.Equal("deep", Assert.Single(innerNode.Connections).Name);
    }

    [Fact]
    public async Task Update_saves_the_fields_but_not_the_position()
    {
        var folder = await _service.CreateFolderAsync("F", null);
        var id = await _service.AddConnectionAsync(NewConnection("old", folder));
        var edited = NewConnection("new");  // FolderId null: must not move it to the root
        edited.Id = id;
        edited.Password = "cipher";
        edited.SyncClipboard = false;

        await _service.UpdateConnectionAsync(edited);

        var saved = Assert.Single((await _service.GetTreeAsync()).Folders).Connections.Single();
        Assert.Equal("new", saved.Name);
        Assert.Equal("cipher", saved.Password);
        Assert.False(saved.SyncClipboard);
        Assert.Equal(folder, saved.FolderId);
    }

    [Fact]
    public async Task Delete_removes_the_connection()
    {
        var id = await _service.AddConnectionAsync(NewConnection("gone"));

        await _service.DeleteConnectionAsync(id);

        Assert.True((await _service.GetTreeAsync()).IsEmpty);
    }

    [Fact]
    public async Task Moving_onto_a_folder_puts_the_connection_at_its_end()
    {
        var folder = await _service.CreateFolderAsync("F", null);
        await _service.AddConnectionAsync(NewConnection("x", folder));
        var moving = await _service.AddConnectionAsync(NewConnection("m"));

        await _service.MoveConnectionAsync(moving, folder, beforeConnectionId: null);

        Assert.Equal(["x", "m"], await NamesInAsync(folder));
        Assert.Empty(await NamesInAsync(null));
    }

    [Fact]
    public async Task Moving_onto_a_connection_puts_it_just_above_in_that_folder()
    {
        var folder = await _service.CreateFolderAsync("F", null);
        await _service.AddConnectionAsync(NewConnection("a", folder));
        var b = await _service.AddConnectionAsync(NewConnection("b", folder));
        var moving = await _service.AddConnectionAsync(NewConnection("m"));

        await _service.MoveConnectionAsync(moving, folder, beforeConnectionId: b);

        Assert.Equal(["a", "m", "b"], await NamesInAsync(folder));
    }

    [Fact]
    public async Task Moving_to_the_root_puts_it_at_the_end_of_the_root()
    {
        var folder = await _service.CreateFolderAsync("F", null);
        var moving = await _service.AddConnectionAsync(NewConnection("m", folder));
        await _service.AddConnectionAsync(NewConnection("r"));

        await _service.MoveConnectionAsync(moving, folderId: null, beforeConnectionId: null);

        Assert.Equal(["r", "m"], await NamesInAsync(null));
        Assert.Empty(await NamesInAsync(folder));
    }

    [Fact]
    public async Task Reordering_within_a_folder_works()
    {
        var a = await _service.AddConnectionAsync(NewConnection("a"));
        await _service.AddConnectionAsync(NewConnection("b"));
        var c = await _service.AddConnectionAsync(NewConnection("c"));

        await _service.MoveConnectionAsync(c, folderId: null, beforeConnectionId: a);

        Assert.Equal(["c", "a", "b"], await NamesInAsync(null));
    }

    [Fact]
    public async Task Several_connections_move_in_the_order_given_above_the_target()
    {
        var folder = await _service.CreateFolderAsync("Servers", null);
        var x = await _service.AddConnectionAsync(NewConnection("x", folder));
        await _service.AddConnectionAsync(NewConnection("y", folder));
        var a = await _service.AddConnectionAsync(NewConnection("a"));
        var b = await _service.AddConnectionAsync(NewConnection("b"));

        Assert.True(await _service.MoveItemsAsync([], [b, a], folder, beforeConnectionId: x));

        Assert.Equal(["b", "a", "x", "y"], await NamesInAsync(folder));
        Assert.Empty(await NamesInAsync(null));
    }

    [Fact]
    public async Task Folders_move_after_the_folders_already_there_taking_their_contents()
    {
        var work = await _service.CreateFolderAsync("Work", null);
        await _service.CreateFolderAsync("Existing", work);
        var servers = await _service.CreateFolderAsync("Servers", null);
        var linux = await _service.CreateFolderAsync("Linux", servers);
        await _service.AddConnectionAsync(NewConnection("db", linux));

        Assert.True(await _service.MoveItemsAsync([servers], [], work));

        var tree = await _service.GetTreeAsync();
        var top = Assert.Single(tree.Folders);
        Assert.Equal(["Existing", "Servers"], top.Folders.Select(f => f.Folder.Name));
        Assert.Equal(["db"], await NamesInAsync(linux));
    }

    [Fact]
    public async Task Folders_move_just_above_another_folder_to_reorder()
    {
        var a = await _service.CreateFolderAsync("A", null);
        await _service.CreateFolderAsync("B", null);
        var c = await _service.CreateFolderAsync("C", null);
        var d = await _service.CreateFolderAsync("D", null);

        Assert.True(await _service.MoveItemsAsync([d, c], [], targetFolderId: null, beforeFolderId: a));

        Assert.Equal(["D", "C", "A", "B"], (await _service.GetTreeAsync()).Folders.Select(f => f.Folder.Name));
    }

    [Fact]
    public async Task A_folder_cannot_move_into_itself_or_its_own_folders()
    {
        var servers = await _service.CreateFolderAsync("Servers", null);
        var linux = await _service.CreateFolderAsync("Linux", servers);
        var web = await _service.AddConnectionAsync(NewConnection("web"));

        Assert.False(await _service.MoveItemsAsync([servers], [web], linux));
        Assert.False(await _service.MoveItemsAsync([servers], [], servers));

        Assert.Equal(["web"], await NamesInAsync(null));
        Assert.Equal("Servers", Assert.Single((await _service.GetTreeAsync()).Folders).Folder.Name);
    }

    [Fact]
    public async Task Items_inside_a_moving_folder_stay_inside_it()
    {
        var servers = await _service.CreateFolderAsync("Servers", null);
        var linux = await _service.CreateFolderAsync("Linux", servers);
        var db = await _service.AddConnectionAsync(NewConnection("db", servers));
        var work = await _service.CreateFolderAsync("Work", null);

        // Selected along with their folder: they go with it, not loose into Work
        Assert.True(await _service.MoveItemsAsync([servers, linux], [db], work));

        Assert.Equal(["db"], await NamesInAsync(servers));
        Assert.Empty(await NamesInAsync(work));
        var moved = Assert.Single(Find((await _service.GetTreeAsync()).Folders, work)!.Folders);
        Assert.Equal("Linux", Assert.Single(moved.Folders).Folder.Name);
    }

    [Fact]
    public async Task Folder_contents_count_everything_at_every_depth()
    {
        var top = await _service.CreateFolderAsync("Top", null);
        var mid = await _service.CreateFolderAsync("Mid", top);
        var low = await _service.CreateFolderAsync("Low", mid);
        await _service.AddConnectionAsync(NewConnection("1", top));
        await _service.AddConnectionAsync(NewConnection("2", mid));
        await _service.AddConnectionAsync(NewConnection("3", low));
        await _service.AddConnectionAsync(NewConnection("outside"));

        // Top holds Mid, Low, and three connections; Low holds one connection
        Assert.Equal(new FolderContents(2, 3), await _service.CountFolderContentsAsync(top));
        Assert.Equal(new FolderContents(0, 1), await _service.CountFolderContentsAsync(low));
    }

    [Fact]
    public async Task Deleting_a_folder_deletes_everything_inside_it_at_every_depth()
    {
        var top = await _service.CreateFolderAsync("Top", null);
        var mid = await _service.CreateFolderAsync("Mid", top);
        var low = await _service.CreateFolderAsync("Low", mid);
        await _service.AddConnectionAsync(NewConnection("1", top));
        await _service.AddConnectionAsync(NewConnection("2", mid));
        await _service.AddConnectionAsync(NewConnection("3", low));
        var sibling = await _service.CreateFolderAsync("Sibling", null);
        await _service.AddConnectionAsync(NewConnection("kept", sibling));
        await _service.AddConnectionAsync(NewConnection("root"));

        await _service.DeleteFolderAsync(top);

        var tree = await _service.GetTreeAsync();
        Assert.Equal("Sibling", Assert.Single(tree.Folders).Folder.Name);
        Assert.Equal(["kept"], await NamesInAsync(sibling));
        Assert.Equal(["root"], await NamesInAsync(null));
        using var db = _database.CreateDbContext();
        Assert.Equal(2, db.Connections.Count());
        Assert.Equal(1, db.Folders.Count());
    }

    [Fact]
    public async Task Folders_are_created_at_the_end_of_their_parent()
    {
        await _service.CreateFolderAsync("first", null);
        await _service.CreateFolderAsync("second", null);

        var names = (await _service.GetTreeAsync()).Folders.Select(f => f.Folder.Name);
        Assert.Equal(["first", "second"], names);
    }

    [Fact]
    public async Task Rename_changes_only_the_name_and_trims_it()
    {
        var folder = await _service.CreateFolderAsync("old folder", null);
        var id = await _service.AddConnectionAsync(NewConnection("old", folder));

        await _service.RenameConnectionAsync(id, "  new  ");
        await _service.RenameFolderAsync(folder, "new folder");

        var node = Assert.Single((await _service.GetTreeAsync()).Folders);
        Assert.Equal("new folder", node.Folder.Name);
        var connection = Assert.Single(node.Connections);
        Assert.Equal("new", connection.Name);
        Assert.Equal("old.example", connection.Host);
        await Assert.ThrowsAsync<ArgumentException>(() => _service.RenameFolderAsync(folder, " "));
    }

    [Fact]
    public void Duplicate_copies_every_field_under_a_new_name_with_no_id()
    {
        var original = NewConnection("web", 3);
        original.Id = 7;
        original.Username = "admin";
        original.Password = "encrypted-password";
        original.KeyFilePath = "key";
        original.KeyPassphrase = "encrypted-passphrase";
        original.Notes = "notes";
        original.SyncClipboard = false;

        var copy = ConnectionService.DuplicateOf(original);

        Assert.Equal(0, copy.Id);
        Assert.Equal("web (copy)", copy.Name);
        Assert.Equal(original.Host, copy.Host);
        Assert.Equal(original.Port, copy.Port);
        Assert.Equal(original.Protocol, copy.Protocol);
        Assert.Equal(original.Username, copy.Username);
        Assert.Equal(original.AuthType, copy.AuthType);
        Assert.Equal(original.Password, copy.Password);
        Assert.Equal(original.KeyFilePath, copy.KeyFilePath);
        Assert.Equal(original.KeyPassphrase, copy.KeyPassphrase);
        Assert.Equal(original.Notes, copy.Notes);
        Assert.False(copy.SyncClipboard);
        Assert.Equal(original.FolderId, copy.FolderId);
    }

    [Fact]
    public void Settings_round_trip_and_overwrite()
    {
        var settings = new SettingsService(_database);

        Assert.Null(settings.Get("k"));
        settings.Set("k", "1");
        settings.Set("k", "2");

        Assert.Equal("2", settings.Get("k"));
    }
}

public sealed class RdpFixedDesktopTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly ConnectionService _service;

    public RdpFixedDesktopTests() => _service = new ConnectionService(_database);

    public void Dispose() => _database.Dispose();

    private async Task<Connection> OnlyConnectionAsync() => Assert.Single((await _service.GetTreeAsync()).RootConnections);

    [Fact]
    public async Task What_a_session_learns_is_saved_and_editing_keeps_it()
    {
        var id = await _service.AddConnectionAsync(new Connection { Name = "win7", Host = "win7", Protocol = "RDP", AuthType = "Password" });
        Assert.False((await OnlyConnectionAsync()).RdpFixedDesktop);

        await _service.SetRdpFixedDesktopAsync(id, true);
        // The editor does not carry the field: saving an edit must not clear it
        await _service.UpdateConnectionAsync(new Connection { Id = id, Name = "renamed", Host = "win7", Protocol = "RDP", AuthType = "Password" });

        var saved = await OnlyConnectionAsync();
        Assert.True(saved.RdpFixedDesktop);
        Assert.True(ConnectionService.DuplicateOf(saved).RdpFixedDesktop);
    }
}

public sealed class DesktopFitTests
{
    [Theory]
    [InlineData(3272, 1832, 200, 1636, 916)]
    [InlineData(1993, 1001, 100, 1992, 1001)]   // width kept even
    [InlineData(300, 300, 200, 200, 200)]       // never below what RDP accepts
    public void Old_servers_open_at_the_size_before_scaling(int width, int height, int scale, int expectedWidth, int expectedHeight)
    {
        Assert.Equal((expectedWidth, expectedHeight), DesktopFit.OpeningSize(width, height, scale));
    }

    [Theory]
    [InlineData(3272, 1832, 1636, 916, 2.0)]    // the usual case: clean doubling
    [InlineData(3271, 1832, 1636, 916, 2.0)]    // a pixel short still doubles
    [InlineData(3272, 1832, 1992, 1318, 1.39)]  // opened at another size: fitted by height
    [InlineData(1000, 800, 2000, 1600, 0.5)]    // larger than the view: shrunk
    [InlineData(0, 0, 100, 100, 1.0)]
    public void Pictures_are_stretched_to_fit_keeping_their_shape(int viewWidth, int viewHeight, int pictureWidth, int pictureHeight, double expected)
    {
        Assert.Equal(expected, DesktopFit.Stretch(viewWidth, viewHeight, pictureWidth, pictureHeight), 2);
    }
}
