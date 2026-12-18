using Microsoft.EntityFrameworkCore;

namespace Converge.Data.Services
{
    // The connection list: folders, connections, and how they are arranged. All of the
    // application's connection and folder work goes through here, never through the UI.
    //
    // Each call uses its own short-lived database context, so nothing returned is
    // tracked: callers get plain objects and send changes back by id. Connection
    // secrets arrive already encrypted (the editor encrypts through Vault) and are
    // stored as given.
    public sealed class ConnectionService
    {
        private readonly IDbContextFactory<ConvergeDbContext> _dbFactory;

        public ConnectionService(IDbContextFactory<ConvergeDbContext> dbFactory) => _dbFactory = dbFactory;

        // The whole tree, ordered: folders then connections at each level.
        public async Task<ConnectionTree> GetTreeAsync()
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var folders = await db.Folders.AsNoTracking().OrderBy(f => f.Order).ToListAsync();
            var connections = await db.Connections.AsNoTracking().OrderBy(c => c.Order).ToListAsync();

            FolderNode Build(Folder folder) => new(
                folder,
                folders.Where(f => f.ParentId == folder.Id).Select(Build).ToList(),
                connections.Where(c => c.FolderId == folder.Id).ToList());

            return new ConnectionTree(
                folders.Where(f => f.ParentId == null).Select(Build).ToList(),
                connections.Where(c => c.FolderId == null).ToList());
        }

        // Adds the connection at the end of its folder (or the root) and returns its id.
        public async Task<int> AddConnectionAsync(Connection connection)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var entity = CopyOf(connection);
            entity.Id = 0;
            entity.Order = await NextConnectionOrderAsync(db, entity.FolderId);
            entity.LastUpdated = DateTime.UtcNow;
            db.Connections.Add(entity);
            await db.SaveChangesAsync();
            return entity.Id;
        }

        // Saves the editable fields of an existing connection. Its place in the tree
        // (folder and order) is changed only by MoveConnectionAsync.
        public async Task UpdateConnectionAsync(Connection connection)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var entity = await db.Connections.FindAsync(connection.Id)
                         ?? throw new InvalidOperationException($"Connection {connection.Id} no longer exists.");

            entity.Name = connection.Name;
            entity.Host = connection.Host;
            entity.Port = connection.Port;
            entity.Protocol = connection.Protocol;
            entity.Username = connection.Username;
            entity.AuthType = connection.AuthType;
            entity.Password = connection.Password;
            entity.KeyFilePath = connection.KeyFilePath;
            entity.KeyPassphrase = connection.KeyPassphrase;
            entity.Notes = connection.Notes;
            entity.SyncClipboard = connection.SyncClipboard;
            entity.TerminalFont = connection.TerminalFont;
            entity.TerminalFontSize = connection.TerminalFontSize;
            entity.Scale = connection.Scale;
            entity.DesktopWidth = connection.DesktopWidth;
            entity.DesktopHeight = connection.DesktopHeight;
            entity.ColourDepth = connection.ColourDepth;
            entity.PictureQuality = connection.PictureQuality;
            entity.GraphicsPipeline = connection.GraphicsPipeline;
            entity.LastUpdated = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        public async Task DeleteConnectionAsync(int connectionId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            await db.Connections.Where(c => c.Id == connectionId).ExecuteDeleteAsync();
        }

        // Moves a connection into a folder (null = root), just above another connection
        // in that folder, or at the end when beforeConnectionId is null or not there.
        // Renumbers the destination folder so the order has no gaps.
        public async Task MoveConnectionAsync(int connectionId, int? folderId, int? beforeConnectionId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var moving = await db.Connections.FindAsync(connectionId);
            if (moving is null)
                return;

            var siblings = await db.Connections
                .Where(c => c.FolderId == folderId && c.Id != connectionId)
                .OrderBy(c => c.Order)
                .ToListAsync();

            var index = beforeConnectionId is int beforeId ? siblings.FindIndex(c => c.Id == beforeId) : -1;
            siblings.Insert(index < 0 ? siblings.Count : index, moving);

            moving.FolderId = folderId;
            for (var i = 0; i < siblings.Count; i++)
                siblings[i].Order = i;

            await db.SaveChangesAsync();
        }

        // Moves several folders and connections at once, in one save, into a folder
        // (null = the top level). Folders go just above beforeFolderId when it is in
        // that folder and not itself moving, else after the folders already there, in
        // the order given; connections go just above beforeConnectionId the same
        // way, else at the end. Anything inside a folder that is moving goes with it
        // and is not moved on its own. False, with nothing changed, when the
        // destination is one of the moving folders or inside one - a folder cannot
        // go inside itself.
        public async Task<bool> MoveItemsAsync(
            IReadOnlyList<int> folderIds, IReadOnlyList<int> connectionIds, int? targetFolderId,
            int? beforeConnectionId = null, int? beforeFolderId = null)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var folders = await db.Folders.ToListAsync();
            var parentOf = folders.ToDictionary(f => f.Id, f => f.ParentId);

            bool Within(int? folderId, HashSet<int> set)
            {
                for (var id = folderId; id is int current; id = parentOf.GetValueOrDefault(current))
                    if (set.Contains(current))
                        return true;
                return false;
            }

            var moving = folderIds.Where(parentOf.ContainsKey).Distinct().ToList();
            var movingSet = moving.ToHashSet();
            if (Within(targetFolderId, movingSet))
                return false;

            // A folder inside another moving folder travels with that one
            var topFolders = moving.Where(id => !Within(parentOf[id], movingSet)).ToList();

            var connectionList = await db.Connections.Where(c => connectionIds.Contains(c.Id)).ToListAsync();
            var movingConnections = connectionIds.Distinct()
                .Select(id => connectionList.FirstOrDefault(c => c.Id == id))
                .Where(c => c is not null && !Within(c.FolderId, movingSet))
                .Select(c => c!)
                .ToList();

            // Folders: the destination's own, with the moving ones above the target
            // folder or after the rest, renumbered
            var byId = folders.ToDictionary(f => f.Id);
            var folderSiblings = folders
                .Where(f => f.ParentId == targetFolderId && !topFolders.Contains(f.Id))
                .OrderBy(f => f.Order)
                .ToList();
            var folderIndex = beforeFolderId is int beforeFolder ? folderSiblings.FindIndex(f => f.Id == beforeFolder) : -1;
            folderSiblings.InsertRange(folderIndex < 0 ? folderSiblings.Count : folderIndex, topFolders.Select(id => byId[id]));
            for (var i = 0; i < folderSiblings.Count; i++)
            {
                folderSiblings[i].ParentId = targetFolderId;
                folderSiblings[i].Order = i;
            }

            // Connections: the destination's own, with the moving ones above the
            // target connection or at the end, renumbered
            var movingIds = movingConnections.Select(c => c.Id).ToHashSet();
            var siblings = await db.Connections
                .Where(c => c.FolderId == targetFolderId && !movingIds.Contains(c.Id))
                .OrderBy(c => c.Order)
                .ToListAsync();
            var index = beforeConnectionId is int beforeId ? siblings.FindIndex(c => c.Id == beforeId) : -1;
            siblings.InsertRange(index < 0 ? siblings.Count : index, movingConnections);
            for (var i = 0; i < siblings.Count; i++)
            {
                siblings[i].FolderId = targetFolderId;
                siblings[i].Order = i;
            }

            await db.SaveChangesAsync();
            return true;
        }

        // Creates a folder at the end of its parent (null = root) and returns its id.
        public async Task<int> CreateFolderAsync(string name, int? parentId)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("A folder needs a name.", nameof(name));

            await using var db = await _dbFactory.CreateDbContextAsync();
            var maxOrder = await db.Folders
                .Where(f => f.ParentId == parentId)
                .Select(f => (int?)f.Order)
                .MaxAsync() ?? -1;

            var folder = new Folder { Name = name.Trim(), ParentId = parentId, Order = maxOrder + 1 };
            db.Folders.Add(folder);
            await db.SaveChangesAsync();
            return folder.Id;
        }

        // Renames only; nothing else about the connection or folder changes.
        public async Task RenameConnectionAsync(int connectionId, string name)
        {
            var newName = RequireName(name);
            await using var db = await _dbFactory.CreateDbContextAsync();
            await db.Connections.Where(c => c.Id == connectionId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, newName).SetProperty(c => c.LastUpdated, DateTime.UtcNow));
        }

        // A password typed at the connect prompt with "Remember" ticked, already
        // encrypted. Not an edit: LastUpdated is left alone.
        // One connection as saved now - for the editor, so it never works on a copy
        // that a session has since changed (a remembered password or font size)
        public async Task<Connection?> GetConnectionAsync(int connectionId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            return await db.Connections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == connectionId);
        }

        // The appearance overrides a session changed itself (the terminal font size
        // set with Ctrl+plus and Ctrl+minus). Not an edit: LastUpdated is left alone.
        public async Task SetAppearanceAsync(Connection connection)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            await db.Connections.Where(c => c.Id == connection.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.TerminalFont, connection.TerminalFont)
                    .SetProperty(c => c.TerminalFontSize, connection.TerminalFontSize)
                    .SetProperty(c => c.Scale, connection.Scale)
                    .SetProperty(c => c.DesktopWidth, connection.DesktopWidth)
                    .SetProperty(c => c.DesktopHeight, connection.DesktopHeight)
                    .SetProperty(c => c.ColourDepth, connection.ColourDepth)
                    .SetProperty(c => c.PictureQuality, connection.PictureQuality)
                    .SetProperty(c => c.GraphicsPipeline, connection.GraphicsPipeline));
        }

        // How a connection's session was last shown (Connection.LastView), as it
        // changes. Not an edit: LastUpdated is left alone.
        public async Task SetLastViewAsync(int connectionId, string? view)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            await db.Connections.Where(c => c.Id == connectionId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.LastView, view));
        }

        // Where a connection's popped-out window was when it closed
        public async Task SetWindowPlaceAsync(int connectionId, int x, int y, int width, int height)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            await db.Connections.Where(c => c.Id == connectionId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.WindowX, x)
                    .SetProperty(c => c.WindowY, y)
                    .SetProperty(c => c.WindowWidth, width)
                    .SetProperty(c => c.WindowHeight, height));
        }

        public async Task SetPasswordAsync(int connectionId, string encryptedPassword)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            await db.Connections.Where(c => c.Id == connectionId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Password, encryptedPassword));
        }

        // What an RDP session learned about its server (Connection.RdpFixedDesktop).
        // Not an edit: LastUpdated is left alone.
        public async Task SetRdpFixedDesktopAsync(int connectionId, bool fixedDesktop)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            await db.Connections.Where(c => c.Id == connectionId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.RdpFixedDesktop, fixedDesktop));
        }

        public async Task RenameFolderAsync(int folderId, string name)
        {
            var newName = RequireName(name);
            await using var db = await _dbFactory.CreateDbContextAsync();
            await db.Folders.Where(f => f.Id == folderId)
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.Name, newName));
        }

        private static string RequireName(string name) =>
            string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("A name cannot be blank.", nameof(name)) : name.Trim();

        // Everything inside a folder, at any depth: subfolders and connections,
        // counted apart. What the delete confirmation reports.
        public async Task<FolderContents> CountFolderContentsAsync(int folderId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var descendants = await DescendantFolderIdsAsync(db, folderId);
            var inside = descendants.Append(folderId).ToList();
            var connections = await db.Connections.CountAsync(c => c.FolderId != null && inside.Contains(c.FolderId.Value));
            return new FolderContents(descendants.Count, connections);
        }

        // Deletes the folder and everything inside it, at any depth, in one transaction.
        public async Task DeleteFolderAsync(int folderId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var descendants = await DescendantFolderIdsAsync(db, folderId);
            var doomed = descendants.Append(folderId).ToList();

            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Connections.Where(c => c.FolderId != null && doomed.Contains(c.FolderId.Value)).ExecuteDeleteAsync();

            // Folder.ParentId is Restrict, so delete deepest first.
            var byDepth = await OrderDeepestFirstAsync(db, doomed);
            foreach (var id in byDepth)
                await db.Folders.Where(f => f.Id == id).ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }

        private static async Task<List<int>> DescendantFolderIdsAsync(ConvergeDbContext db, int folderId)
        {
            var all = await db.Folders.AsNoTracking().Select(f => new { f.Id, f.ParentId }).ToListAsync();
            var result = new List<int>();
            var queue = new Queue<int>([folderId]);
            while (queue.Count > 0)
            {
                var parent = queue.Dequeue();
                foreach (var child in all.Where(f => f.ParentId == parent))
                {
                    result.Add(child.Id);
                    queue.Enqueue(child.Id);
                }
            }
            return result;
        }

        private static async Task<List<int>> OrderDeepestFirstAsync(ConvergeDbContext db, List<int> folderIds)
        {
            var parents = await db.Folders.AsNoTracking()
                .Where(f => folderIds.Contains(f.Id))
                .ToDictionaryAsync(f => f.Id, f => f.ParentId);

            int Depth(int id) => parents.TryGetValue(id, out var parent) && parent is int p && parents.ContainsKey(p)
                ? 1 + Depth(p)
                : 0;

            return folderIds.OrderByDescending(Depth).ToList();
        }

        private static async Task<int> NextConnectionOrderAsync(ConvergeDbContext db, int? folderId)
        {
            var maxOrder = await db.Connections
                .Where(c => c.FolderId == folderId)
                .Select(c => (int?)c.Order)
                .MaxAsync();
            return (maxOrder ?? -1) + 1;
        }

        // A new, unsaved connection with every field of the original, named
        // "<name> (copy)", in the same folder. Secrets are copied still encrypted.
        public static Connection DuplicateOf(Connection original)
        {
            var copy = CopyOf(original);
            copy.Id = 0;
            copy.Name = $"{original.Name} (copy)";
            return copy;
        }

        private static Connection CopyOf(Connection c) => new()
        {
            Id = c.Id,
            Name = c.Name,
            Host = c.Host,
            Port = c.Port,
            Protocol = c.Protocol,
            Username = c.Username,
            AuthType = c.AuthType,
            Password = c.Password,
            KeyFilePath = c.KeyFilePath,
            KeyPassphrase = c.KeyPassphrase,
            Notes = c.Notes,
            SyncClipboard = c.SyncClipboard,
            RdpFixedDesktop = c.RdpFixedDesktop,
            TerminalFont = c.TerminalFont,
            TerminalFontSize = c.TerminalFontSize,
            Scale = c.Scale,
            DesktopWidth = c.DesktopWidth,
            DesktopHeight = c.DesktopHeight,
            ColourDepth = c.ColourDepth,
            PictureQuality = c.PictureQuality,
            GraphicsPipeline = c.GraphicsPipeline,
            LastView = c.LastView,
            WindowX = c.WindowX,
            WindowY = c.WindowY,
            WindowWidth = c.WindowWidth,
            WindowHeight = c.WindowHeight,
            LastUpdated = c.LastUpdated,
            FolderId = c.FolderId,
            Order = c.Order
        };
    }

    // What is inside a folder, at any depth
    public sealed record FolderContents(int Folders, int Connections)
    {
        public bool IsEmpty => Folders == 0 && Connections == 0;
    }

    // The tree as plain data, ordered: at each level, folders then connections.
    public sealed record ConnectionTree(IReadOnlyList<FolderNode> Folders, IReadOnlyList<Connection> RootConnections)
    {
        public bool IsEmpty => Folders.Count == 0 && RootConnections.Count == 0;

        // Every connection, at any depth
        public IEnumerable<Connection> AllConnections =>
            RootConnections.Concat(Folders.SelectMany(Within));

        private static IEnumerable<Connection> Within(FolderNode folder) =>
            folder.Connections.Concat(folder.Folders.SelectMany(Within));

        // Only the connections whose name or host contains the text (ignoring case),
        // and the folders that lead to them. Blank text returns the tree unchanged.
        public ConnectionTree Filter(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return this;

            var term = text.Trim();
            return new ConnectionTree(FilterFolders(Folders, term), RootConnections.Where(c => Matches(c, term)).ToList());
        }

        private static List<FolderNode> FilterFolders(IEnumerable<FolderNode> folders, string term) =>
            folders
                .Select(f => new FolderNode(f.Folder, FilterFolders(f.Folders, term), f.Connections.Where(c => Matches(c, term)).ToList()))
                .Where(f => f.Folders.Count > 0 || f.Connections.Count > 0)
                .ToList();

        private static bool Matches(Connection connection, string term) =>
            connection.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || connection.Host.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    public sealed record FolderNode(Folder Folder, IReadOnlyList<FolderNode> Folders, IReadOnlyList<Connection> Connections);
}
