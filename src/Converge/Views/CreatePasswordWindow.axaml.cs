using Avalonia.Controls;
using Converge.ViewModels;

namespace Converge.Views;

// Set or change the master password. The work is in CreatePasswordViewModel; this
// window only decides where the cursor starts.
public partial class CreatePasswordWindow : Window
{
    public CreatePasswordWindow()
    {
        InitializeComponent();

        Opened += (_, _) =>
        {
            if (DataContext is CreatePasswordViewModel { IsChanging: true })
                OldPasswordBox.Focus();
            else
                NewPasswordBox.Focus();
        };
    }
}
