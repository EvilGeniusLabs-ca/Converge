using Avalonia.Controls;

namespace Converge.Views;

// Unlock the vault at startup. The work is in EnterPasswordViewModel.
public partial class EnterPasswordWindow : Window
{
    public EnterPasswordWindow()
    {
        InitializeComponent();
        Opened += (_, _) => PasswordBox.Focus();
    }
}
