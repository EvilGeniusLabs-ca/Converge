using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Converge.Data;
using Converge.Data.Services;
using Converge.ViewModels;
using Converge.Views;

namespace Converge.Services
{
    // Shows the application's dialogs, owned by the main window.
    public sealed class DialogService : IDialogService
    {
        private readonly Vault _vault;
        private readonly VaultStore _vaultStore;
        private readonly IAboutMusic _aboutMusic;

        public DialogService(Vault vault, VaultStore vaultStore, IAboutMusic aboutMusic)
        {
            _vault = vault;
            _vaultStore = vaultStore;
            _aboutMusic = aboutMusic;
        }

        private static Window Owner =>
            (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow
            ?? throw new InvalidOperationException("Dialogs need the main window to be open.");

        // Shows the window over the main window with the view model behind it, and
        // closes it when the view model says it is finished. Closed any other way
        // (the window's X), the result is default: false or null.
        // owner: the window it opens over, when that is not the main window.
        private static async Task<TResult?> ShowAsync<TResult>(Window window, IDialogViewModel<TResult> viewModel, Window? owner = null)
        {
            TResult? result = default;
            window.DataContext = viewModel;
            viewModel.CloseRequested += r =>
            {
                result = r;
                window.Close();
            };
            await window.ShowDialog(owner ?? Owner);
            return result;
        }

        // Read top to bottom: the question, then the buttons bottom right where
        // reading ends, as in every other dialog. Enter goes ahead and Esc cancels;
        // for what cannot be undone, Enter cancels too.
        public async Task<bool> ConfirmAsync(string message, ConfirmButtons? buttons = null)
        {
            buttons ??= ConfirmButtons.YesNo;
            var confirmed = false;

            var dialog = new Window
            {
                Width = 420,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                Title = buttons.Title,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };

            var confirm = new Button { Content = buttons.Confirm, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = !buttons.Destructive };
            var cancel = new Button { Content = buttons.Cancel, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true, IsDefault = buttons.Destructive };
            confirm.Click += (_, _) => { confirmed = true; dialog.Close(); };
            cancel.Click += (_, _) => dialog.Close();

            dialog.Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 16,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { confirm, cancel }
                    }
                }
            };
            // The button Enter presses starts with the focus, so it is the one shown
            dialog.Opened += (_, _) => (buttons.Destructive ? cancel : confirm).Focus();

            // Closing with the window's X leaves confirmed false: counts as cancel
            await dialog.ShowDialog(Owner);
            return confirmed;
        }

        // Read top to bottom: the notice, the choice about it, then OK where reading
        // ends (interface rules: the closing button finishes reading)
        public async Task<bool> ShowNoticeAsync(string title, string message)
        {
            var dialog = new Window
            {
                Width = 440,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                Title = title,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };

            var dontShow = new CheckBox { Content = "Don't show this again" };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
            ok.Click += (_, _) => dialog.Close();

            dialog.Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    dontShow,
                    ok
                }
            };

            // Closed with the window's X, the tick still counts: the user said it
            await dialog.ShowDialog(Owner);
            return dontShow.IsChecked == true;
        }

        // As ShowNoticeAsync: the message, then OK bottom right where reading ends;
        // Enter and Esc both close it
        public async Task ShowMessageAsync(string message, string title = "Notice")
        {
            var dialog = new Window
            {
                Width = 420,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                Title = title,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };

            var ok = new Button
            {
                Content = "OK",
                MinWidth = 80,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                IsDefault = true,
                IsCancel = true
            };
            ok.Click += (_, _) => dialog.Close();

            dialog.Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 16,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    ok
                }
            };
            dialog.Opened += (_, _) => ok.Focus();

            await dialog.ShowDialog(Owner);
        }

        public async Task<string?> PromptAsync(string title, string prompt, string initialText = "")
        {
            var dialog = new PromptDialog(title, prompt, initialText);
            return await dialog.ShowDialog<bool?>(Owner) == true ? dialog.Result : null;
        }

        public async Task<string?> PromptPasswordAsync(string title, string prompt)
        {
            var dialog = new PromptDialog(title, prompt, hideInput: true);
            return await dialog.ShowDialog<bool?>(Owner) == true ? dialog.Result : null;
        }

        public async Task<Converge.Sessions.PasswordReply?> PromptConnectionPasswordAsync(string title, string prompt)
        {
            var dialog = new PromptDialog(title, prompt, hideInput: true, offerRemember: true);
            return await dialog.ShowDialog<bool?>(Owner) == true && dialog.Result is { } password
                ? new Converge.Sessions.PasswordReply(password, dialog.Remember)
                : null;
        }

        public async Task<string?> PickSaveFileAsync(string title, string suggestedName, string? startFolder, string fileTypeName, string pattern)
        {
            var storage = Owner.StorageProvider;
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedName,
                SuggestedStartLocation = await FolderAsync(storage, startFolder),
                DefaultExtension = System.IO.Path.GetExtension(pattern),
                ShowOverwritePrompt = true,
                FileTypeChoices = [new FilePickerFileType(fileTypeName) { Patterns = [pattern] }]
            });
            return file?.TryGetLocalPath();
        }

        public async Task<string?> PickFolderAsync(string title, string? startFolder)
        {
            var storage = Owner.StorageProvider;
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                SuggestedStartLocation = await FolderAsync(storage, startFolder)
            });
            return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        }

        public async Task<string?> PickOpenFileAsync(string title, string? startFolder, string fileTypeName, string[] patterns)
        {
            var storage = Owner.StorageProvider;
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                SuggestedStartLocation = await FolderAsync(storage, startFolder),
                FileTypeFilter = [new FilePickerFileType(fileTypeName) { Patterns = patterns }]
            });
            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        }

        // A folder the dialog can open in; null (the system's choice) if it is gone
        private static async Task<IStorageFolder?> FolderAsync(IStorageProvider storage, string? path) =>
            string.IsNullOrWhiteSpace(path) || !System.IO.Directory.Exists(path)
                ? null
                : await storage.TryGetFolderFromPathAsync(path);

        public Task<Connection?> EditConnectionAsync(Connection? connection)
        {
            var window = new ConnectionEditorWindow();
            var editor = new ConnectionEditorViewModel(_vault, new WindowFilePicker(window), connection);
            editor.UseFonts(FixedWidthFonts.Installed);
            return ShowAsync(window, editor);
        }

        public Task<FolderChoice?> PickTargetFolderAsync(string prompt, IReadOnlyList<FolderChoice> folders) =>
            ShowAsync(new MoveToFolderWindow(), new MoveToFolderViewModel(prompt, folders));

        public Task<AppSettings?> EditSettingsAsync(AppSettings current) =>
            ShowAsync(new SettingsWindow(), new SettingsViewModel(current));

        public async Task<string?> CreateMasterPasswordAsync()
        {
            var viewModel = new CreatePasswordViewModel(_vaultStore, changing: false);
            return await ShowAsync(new CreatePasswordWindow(), viewModel) ? viewModel.EnteredPassword : null;
        }

        // The view model unlocks the vault itself and stays open on a wrong password
        public Task<bool> UnlockVaultAsync() =>
            ShowAsync(new EnterPasswordWindow(), new EnterPasswordViewModel(_vaultStore));

        public Task ShowAboutAsync()
        {
            var window = new AboutWindow();
            var viewModel = new AboutViewModel(new WindowLinkOpener(window), () => ShowNoticesAsync(window), _aboutMusic);
            // The window's own events, not the end of ShowAsync: Closed comes however
            // the window closes, Converge closing under it included, when the
            // continuation after ShowDialog may never run
            window.Opened += (_, _) => viewModel.Opened();
            window.Closed += (_, _) => viewModel.Closed();
            return ShowAsync(window, viewModel);
        }

        // From About, over the About window
        private static Task ShowNoticesAsync(Window owner)
        {
            var window = new ThirdPartyNoticesWindow();
            return ShowAsync(window, new ThirdPartyNoticesViewModel(ThirdPartyNotices.Load(), new WindowLinkOpener(window)), owner);
        }

        // The view model changes the password itself and finishes only once it is saved
        public Task<bool> ChangeMasterPasswordAsync() =>
            ShowAsync(new CreatePasswordWindow(), new CreatePasswordViewModel(_vaultStore, changing: true));
    }
}
