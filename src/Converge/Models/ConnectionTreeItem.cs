using System.Collections.ObjectModel;
using Converge.Data;

namespace Converge.Models;

// One row in the connection tree: a folder (FolderId set) or a connection (Connection
// set).
public class ConnectionTreeItem : IOrderItem
{
    public string Name { get; set; } = string.Empty;
    public int? FolderId { get; set; }
    public int? ConnectionId => Connection?.Id;
    // Optional: holds the actual connection object (null if this is a folder)
    public Connection? Connection { get; set; }
    // Child folders or connections
    public ObservableCollection<ConnectionTreeItem> Children { get; set; } = new();
    public bool HasChildren => Children.Count > 0 || (Connection == null);

    // Bound two-way to the TreeViewItem, so the view model knows which folders are
    // open when it rebuilds the tree.
    public bool IsExpanded { get; set; }

    public int Id => Connection?.Id ?? Folder?.Id ?? 0;
    public int Order => (Connection as IOrderItem)?.Order
                  ?? (Folder as IOrderItem)?.Order
                  ?? 0;

    public Folder? Folder { get; set; }
}
