using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Converge.Data.Services;

namespace Converge.ViewModels
{
    // Two modes. Create (first run): collects the new master password; the caller
    // creates the vault with EnteredPassword. Change: asks for the old password too and
    // changes it through VaultStore, which is all or nothing - the dialog finishes only
    // once the change has been saved.
    public partial class CreatePasswordViewModel : ObservableObject, IDialogViewModel<bool>
    {
        private readonly VaultStore _vault;

        public event Action<bool>? CloseRequested;

        public bool IsChanging { get; }
        public string Title => IsChanging ? "Change Master Password" : "Set Master Password";

        // What the password is for and what losing it costs, worded for the mode:
        // on first run there is nothing to change yet
        public string Intro => IsChanging
            ? "Choose a new master password. Everything Converge stores will be encrypted with it."
            : "Choose a master password. Converge encrypts everything it stores with it: your connections, your folders and the passwords you save.";

        public string Warning => IsChanging
            ? "It cannot be recovered. If you forget it, nothing Converge has stored can be opened again, saved passwords included. Backups made before the change still open only with the old one."
            : "It cannot be recovered. If you forget it, nothing Converge has stored can be opened again, saved passwords included, and you start over with an empty list. Keep it somewhere safe.";

        public string NewPasswordLabel => IsChanging ? "New master password:" : "Master password:";
        public string ActionText => IsChanging ? "Change Password" : "Set Password";

        // Set once the dialog finishes with true
        public string? EnteredPassword { get; private set; }

        [ObservableProperty]
        private string? oldPassword;

        [ObservableProperty]
        private string? newPassword;

        [ObservableProperty]
        private string? confirmPassword;

        [ObservableProperty]
        private string error = string.Empty;

        public CreatePasswordViewModel(VaultStore vault, bool changing)
        {
            _vault = vault;
            IsChanging = changing;
        }

        [RelayCommand]
        private void Ok()
        {
            if (string.IsNullOrWhiteSpace(NewPassword))
            {
                Error = "New password cannot be empty.";
                return;
            }

            if (NewPassword != ConfirmPassword)
            {
                Error = "Passwords do not match.";
                return;
            }

            if (IsChanging)
            {
                var result = _vault.ChangePassword(OldPassword ?? string.Empty, NewPassword);
                if (!result.Succeeded)
                {
                    Error = result.Error ?? "The password could not be changed.";
                    return;
                }
            }

            EnteredPassword = NewPassword;
            CloseRequested?.Invoke(true);
        }

        [RelayCommand]
        private void Cancel() => CloseRequested?.Invoke(false);
    }
}
