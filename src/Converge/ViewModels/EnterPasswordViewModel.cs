using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Converge.Data.Services;

namespace Converge.ViewModels
{
    // Startup: asks for the master password and unlocks the vault. Stays open on a
    // wrong password; finishes with true once unlocked, false on Cancel.
    public partial class EnterPasswordViewModel : ObservableObject, IDialogViewModel<bool>
    {
        private readonly VaultStore _vault;

        public event Action<bool>? CloseRequested;

        [ObservableProperty]
        private string? password;

        [ObservableProperty]
        private string error = string.Empty;

        public EnterPasswordViewModel(VaultStore vault) => _vault = vault;

        [RelayCommand]
        private void Ok()
        {
            if (string.IsNullOrWhiteSpace(Password))
            {
                Error = "Password cannot be empty.";
                return;
            }

            if (_vault.TryUnlock(Password))
            {
                CloseRequested?.Invoke(true);
                return;
            }

            Error = "Incorrect password. Please try again.";
            Password = string.Empty;
        }

        [RelayCommand]
        private void Cancel() => CloseRequested?.Invoke(false);
    }
}
