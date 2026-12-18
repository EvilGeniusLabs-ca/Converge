using System.Threading.Tasks;
using Converge.Data;

namespace Converge.Services
{
    // Everything a view model may ask the user, without knowing which window asks it.
    // The app shows real dialogs (DialogService); tests answer with a fake.
    // The words on a confirmation: its title, the button that goes ahead and the one
    // that does not. Destructive: Enter means Cancel, for what cannot be undone.
    public sealed record ConfirmButtons(string Title, string Confirm, string Cancel = "Cancel", bool Destructive = false)
    {
        public static ConfirmButtons YesNo { get; } = new("Confirm", "Yes", "No");
    }

    public interface IDialogService
    {
        // True when the user goes ahead; closing the dialog counts as cancel.
        // buttons: what the buttons say; Yes/No when not given.
        Task<bool> ConfirmAsync(string message, ConfirmButtons? buttons = null);

        Task ShowMessageAsync(string message, string title = "Notice");

        // A notice with "Don't show this again" (unticked). True when it was ticked.
        Task<bool> ShowNoticeAsync(string title, string message);

        // The text entered, trimmed, or null on Cancel. initialText starts in the box,
        // selected, so typing replaces it.
        Task<string?> PromptAsync(string title, string prompt, string initialText = "");

        // Opens the connection editor: blank for null, a copy of the connection otherwise.
        // Returns the saved connection (secrets encrypted) or null on Cancel.
        Task<Connection?> EditConnectionAsync(Connection? connection);

        // Converge's own settings; null on Cancel
        Task<Converge.ViewModels.AppSettings?> EditSettingsAsync(Converge.ViewModels.AppSettings current);

        // First run: the new master password, or null if the user backed out.
        Task<string?> CreateMasterPasswordAsync();

        // Startup: true once the vault is unlocked, false if the user backed out.
        Task<bool> UnlockVaultAsync();

        // True once the master password has been changed and saved.
        Task<bool> ChangeMasterPasswordAsync();

        // Help --> About, until the user closes it.
        Task ShowAboutAsync();

        // Like PromptAsync, with the text hidden as it is typed.
        Task<string?> PromptPasswordAsync(string title, string prompt);

        // A connection's password, with "Remember this password" (unticked).
        // Null if cancelled.
        Task<Converge.Sessions.PasswordReply?> PromptConnectionPasswordAsync(string title, string prompt);

        // Move to Folder: one of the folders offered (FolderId null for the top
        // level), or null on Cancel
        Task<Converge.ViewModels.FolderChoice?> PickTargetFolderAsync(string prompt, IReadOnlyList<Converge.ViewModels.FolderChoice> folders);

        // The system save dialog, opening in startFolder (when it exists) with
        // suggestedName filled in. The chosen path, or null on Cancel.
        Task<string?> PickSaveFileAsync(string title, string suggestedName, string? startFolder, string fileTypeName, string pattern);

        // The system open dialog, opening in startFolder (when it exists), showing
        // files that match the patterns. The chosen path, or null on Cancel.
        Task<string?> PickOpenFileAsync(string title, string? startFolder, string fileTypeName, string[] patterns);

        // The system folder dialog, opening in startFolder (when it exists). The chosen
        // folder, or null on Cancel.
        Task<string?> PickFolderAsync(string title, string? startFolder);
    }
}
