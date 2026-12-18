using Avalonia.Controls;

namespace Converge.Views;

// The connection editor. The work is in ConnectionEditorViewModel.
public partial class ConnectionEditorWindow : Window
{
    public ConnectionEditorWindow()
    {
        InitializeComponent();
        this.Icon = Converge.Utilities.AppIcon.Load();
    }
}
