using Converge.Data;
using Converge.Data.Services;
using Converge.Services;
using Converge.ViewModels;

namespace Converge.Tests;

// The password dialogs and the connection editor, without their windows.
public sealed class DialogViewModelTests : IDisposable
{
    private const string MasterPassword = "correct horse";

    private readonly TestDatabase _database = new(fresh: true);
    private readonly Vault _vault = new(iterations: 1_000);
    private readonly VaultStore _store;

    public DialogViewModelTests()
    {
        _store = new VaultStore(_database, _vault, _database.File);
        _store.Create(MasterPassword);
    }

    public void Dispose() => _database.Dispose();

    // Records whether and how the dialog finished
    private sealed class Outcome<T>
    {
        public bool Closed { get; private set; }
        public T? Result { get; private set; }

        public Outcome(IDialogViewModel<T> viewModel) =>
            viewModel.CloseRequested += r => { Closed = true; Result = r; };
    }

    private sealed class FakePicker(string? path) : IFilePicker
    {
        public Task<string?> PickFileAsync(string title) => Task.FromResult(path);
    }

    [Fact]
    public void Unlock_rejects_an_empty_password_and_stays_open()
    {
        var vm = new EnterPasswordViewModel(_store);
        var outcome = new Outcome<bool>(vm);

        vm.OkCommand.Execute(null);

        Assert.False(outcome.Closed);
        Assert.Equal("Password cannot be empty.", vm.Error);
    }

    [Fact]
    public void Unlock_with_a_wrong_password_stays_open_and_clears_the_box()
    {
        _vault.Lock();
        var vm = new EnterPasswordViewModel(_store) { Password = "wrong" };
        var outcome = new Outcome<bool>(vm);

        vm.OkCommand.Execute(null);

        Assert.False(outcome.Closed);
        Assert.False(_vault.IsUnlocked);
        Assert.Equal(string.Empty, vm.Password);
        Assert.StartsWith("Incorrect password", vm.Error);
    }

    [Fact]
    public void Unlock_with_the_right_password_unlocks_and_finishes_true()
    {
        _vault.Lock();
        var vm = new EnterPasswordViewModel(_store) { Password = MasterPassword };
        var outcome = new Outcome<bool>(vm);

        vm.OkCommand.Execute(null);

        Assert.True(outcome.Closed);
        Assert.True(outcome.Result);
        Assert.True(_vault.IsUnlocked);
    }

    [Fact]
    public void Cancel_finishes_false()
    {
        var vm = new EnterPasswordViewModel(_store);
        var outcome = new Outcome<bool>(vm);

        vm.CancelCommand.Execute(null);

        Assert.True(outcome.Closed);
        Assert.False(outcome.Result);
    }

    [Fact]
    public void Create_rejects_mismatched_passwords()
    {
        var vm = new CreatePasswordViewModel(_store, changing: false) { NewPassword = "one", ConfirmPassword = "two" };
        var outcome = new Outcome<bool>(vm);

        vm.OkCommand.Execute(null);

        Assert.False(outcome.Closed);
        Assert.Equal("Passwords do not match.", vm.Error);
    }

    [Fact]
    public void Create_returns_the_new_password()
    {
        var vm = new CreatePasswordViewModel(_store, changing: false) { NewPassword = "new one", ConfirmPassword = "new one" };
        var outcome = new Outcome<bool>(vm);

        vm.OkCommand.Execute(null);

        Assert.True(outcome.Result);
        Assert.Equal("new one", vm.EnteredPassword);
    }

    [Fact]
    public void Change_with_a_wrong_old_password_stays_open_and_changes_nothing()
    {
        var vm = new CreatePasswordViewModel(_store, changing: true)
        {
            OldPassword = "wrong",
            NewPassword = "new one",
            ConfirmPassword = "new one"
        };
        var outcome = new Outcome<bool>(vm);

        vm.OkCommand.Execute(null);

        Assert.False(outcome.Closed);
        Assert.NotEmpty(vm.Error);
        Assert.True(_store.TryUnlock(MasterPassword));
    }

    [Fact]
    public void Change_with_the_right_old_password_changes_it()
    {
        var vm = new CreatePasswordViewModel(_store, changing: true)
        {
            OldPassword = MasterPassword,
            NewPassword = "new one",
            ConfirmPassword = "new one"
        };
        var outcome = new Outcome<bool>(vm);

        vm.OkCommand.Execute(null);

        Assert.True(outcome.Result);
        Assert.False(_store.TryUnlock(MasterPassword));
        Assert.True(_store.TryUnlock("new one"));
    }

    [Fact]
    public void Editor_save_encrypts_the_password()
    {
        var vm = new ConnectionEditorViewModel(_vault, new FakePicker(null))
        {
            Name = "web",
            Password = "hunter2"
        };
        var outcome = new Outcome<Connection?>(vm);

        vm.SaveCommand.Execute(null);

        var saved = Assert.IsType<Connection>(outcome.Result);
        Assert.NotEqual("hunter2", saved.Password);
        Assert.Equal("hunter2", _vault.DecryptOptional(saved.Password));
    }

    [Fact]
    public void Editor_carries_appearance_settings_it_does_not_show_yet()
    {
        var stored = new Connection { Name = "web", Protocol = "SSH", TerminalFontSize = 18, Scale = 150, DesktopWidth = 843, DesktopHeight = 843, GraphicsPipeline = true };

        var edited = new ConnectionEditorViewModel(_vault, new FakePicker(null), stored).Connection;

        Assert.Equal(18, edited.TerminalFontSize);
        Assert.Equal(150, edited.Scale);
        Assert.Equal(843, edited.DesktopWidth);
        Assert.True(edited.GraphicsPipeline);
    }

    private ConnectionEditorViewModel AppearanceEditor(Connection stored)
    {
        var vm = new ConnectionEditorViewModel(_vault, new FakePicker(null), stored);
        vm.UseFonts(["Consolas", "Courier New"]);
        return vm;
    }

    [Fact]
    public void Display_settings_start_at_default_and_say_what_the_default_is()
    {
        var vm = AppearanceEditor(new Connection { Name = "win", Protocol = "RDP" });

        Assert.Equal("Default (Automatic (this monitor's scaling))", vm.SelectedScale?.Label);
        Assert.Equal("Default (Fit the tab)", vm.SelectedDesktopSize?.Label);
        Assert.Equal("Default (Highest Quality (32 bit))", vm.SelectedColour?.Label);
        Assert.StartsWith("Auto (", vm.SelectedPipeline?.Label);
        Assert.True(vm.ShowRdpAppearance);
        Assert.False(vm.ShowSshAppearance);
    }

    [Fact]
    public void Picking_a_value_sets_the_override_and_default_clears_it()
    {
        var vm = AppearanceEditor(new Connection { Name = "win", Protocol = "RDP" });

        vm.SelectedScale = vm.ScaleChoices.Single(c => c.Label == "200%");
        vm.SelectedColour = vm.ColourChoices.Single(c => c.Label == "High Color (16 bit)");
        Assert.Equal(200, vm.Connection.Scale);
        Assert.Equal(16, vm.Connection.ColourDepth);

        vm.SelectedScale = vm.ScaleChoices[0];
        Assert.Null(vm.Connection.Scale);
    }

    [Fact]
    public void A_custom_desktop_size_is_typed_in_and_kept_on_reopening()
    {
        var vm = AppearanceEditor(new Connection { Name = "cnc", Protocol = "RDP" });
        Assert.False(vm.IsCustomSize);

        vm.SelectedDesktopSize = vm.DesktopSizeChoices[^1];
        Assert.True(vm.IsCustomSize);
        vm.CustomWidth = 843;
        vm.CustomHeight = 843;
        Assert.Equal((843, 843), (vm.Connection.DesktopWidth, vm.Connection.DesktopHeight));

        var reopened = AppearanceEditor(vm.Connection);
        Assert.True(reopened.IsCustomSize);
        Assert.Equal("Custom...", reopened.SelectedDesktopSize?.Label);
    }

    [Fact]
    public void Each_protocol_gets_its_own_settings_in_its_own_words()
    {
        var vm = AppearanceEditor(new Connection { Name = "x", Protocol = "SSH", TerminalFontSize = 15 });
        Assert.True(vm.ShowSshAppearance);
        Assert.Contains(vm.FontChoices, c => c.Label == "Consolas");
        // A size set with Ctrl+plus is in the list and selected
        Assert.Equal("15 pt", vm.SelectedFontSize?.Label);

        vm.Protocol = "VNC";
        Assert.Equal(["Default (Full colour)", "Full colour", "16-bit colour", "256 colours"], vm.ColourChoices.Select(c => c.Label));
        Assert.True(vm.ShowColourAndQuality);
        Assert.True(vm.ShowSizeAndScale);

        vm.Protocol = "Mac";
        Assert.False(vm.ShowSizeAndScale);
        Assert.True(vm.ShowMacAppearance);
        // The Mac closes the connection at 256 colours (2026-10-08)
        Assert.Equal(["Default (Full colour)", "Full colour", "16-bit colour"], vm.ColourChoices.Select(c => c.Label));
    }

    [Fact]
    public void Settings_start_from_the_current_values_and_save_what_is_chosen()
    {
        var vm = new SettingsViewModel(new AppSettings(LogDetail.Detailed, 14));
        AppSettings? saved = null;
        vm.CloseRequested += s => saved = s;
        Assert.Equal(LogDetail.Detailed, vm.SelectedLogLevel.Value);
        Assert.Equal("Logs older than 14 days are deleted.", vm.DaysKeptMeaning);

        vm.SelectedLogLevel = vm.LogLevels.Single(l => Equals(l.Value, LogDetail.Off));
        vm.LogDaysKept = 0;
        Assert.Equal("Logs are kept forever.", vm.DaysKeptMeaning);
        vm.SaveCommand.Execute(null);

        Assert.Equal(new AppSettings(LogDetail.Off, 0), saved);
    }

    [Fact]
    public void Settings_carry_the_command_key_choice()
    {
        var vm = new SettingsViewModel(new AppSettings(LogDetail.Info, 14, CommandKey.Control));
        AppSettings? saved = null;
        vm.CloseRequested += s => saved = s;
        Assert.Equal(CommandKey.Control, vm.SelectedCommandKey.Value);

        vm.SelectedCommandKey = vm.CommandKeys.Single(k => Equals(k.Value, CommandKey.WindowsKey));
        vm.SaveCommand.Execute(null);

        Assert.Equal(new AppSettings(LogDetail.Info, 14, CommandKey.WindowsKey), saved);
    }

    [Fact]
    public void Editor_shows_a_stored_password_decrypted()
    {
        var stored = new Connection { Name = "web", Password = _vault.EncryptOptional("hunter2") };

        var vm = new ConnectionEditorViewModel(_vault, new FakePicker(null), stored);

        Assert.Equal("hunter2", vm.Password);
    }

    [Fact]
    public void Editor_protocol_change_fills_in_the_default_port()
    {
        var vm = new ConnectionEditorViewModel(_vault, new FakePicker(null));
        Assert.Equal(22, vm.Port);

        vm.Protocol = "RDP";
        Assert.Equal(3389, vm.Port);

        vm.Protocol = "VNC";
        Assert.Equal(5900, vm.Port);

        vm.Protocol = "SSH";
        vm.Protocol = "Mac";
        Assert.Equal(5900, vm.Port);
        Assert.Equal(["SSH", "RDP", "VNC", "Mac"], vm.ProtocolOptions);
    }

    [Fact]
    public void Editor_protocol_change_fills_in_an_empty_port()
    {
        var vm = new ConnectionEditorViewModel(_vault, new FakePicker(null)) { Port = 0 };

        vm.Protocol = "RDP";

        Assert.Equal(3389, vm.Port);
    }

    [Fact]
    public void Editor_protocol_change_keeps_a_custom_port()
    {
        var vm = new ConnectionEditorViewModel(_vault, new FakePicker(null)) { Port = 2222 };

        vm.Protocol = "VNC";

        Assert.Equal(2222, vm.Port);
    }

    [Fact]
    public void Editor_offers_the_clipboard_switch_for_rdp_and_vnc_only_and_keeps_it()
    {
        var vm = new ConnectionEditorViewModel(_vault, new FakePicker(null));
        Assert.True(vm.SyncClipboard);
        Assert.False(vm.ShowClipboardOption);

        vm.Protocol = "RDP";
        Assert.True(vm.ShowClipboardOption);
        vm.Protocol = "VNC";
        Assert.True(vm.ShowClipboardOption);
        vm.Protocol = "Mac";
        Assert.True(vm.ShowClipboardOption);

        var stored = new Connection { Name = "win", Protocol = "RDP", SyncClipboard = false };
        Assert.False(new ConnectionEditorViewModel(_vault, new FakePicker(null), stored).SyncClipboard);
    }

    [Fact]
    public void Editor_cancel_finishes_with_null()
    {
        var vm = new ConnectionEditorViewModel(_vault, new FakePicker(null));
        var outcome = new Outcome<Connection?>(vm);

        vm.CancelCommand.Execute(null);

        Assert.True(outcome.Closed);
        Assert.Null(outcome.Result);
    }

    [Fact]
    public async Task Editor_browse_fills_in_the_chosen_key_file_and_keeps_it_when_cancelled()
    {
        var vm = new ConnectionEditorViewModel(_vault, new FakePicker("/home/me/.ssh/id_ed25519"));
        await vm.BrowseKeyFileCommand.ExecuteAsync(null);
        Assert.Equal("/home/me/.ssh/id_ed25519", vm.KeyFilePath);

        var cancelled = new ConnectionEditorViewModel(_vault, new FakePicker(null)) { KeyFilePath = "kept" };
        await cancelled.BrowseKeyFileCommand.ExecuteAsync(null);
        Assert.Equal("kept", cancelled.KeyFilePath);
    }
}
