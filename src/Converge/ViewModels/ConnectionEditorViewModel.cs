using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Converge.Data;
using Converge.Data.Services;
using Converge.Services;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Converge.ViewModels;

// The connection editor. Finishes with the saved connection (secrets encrypted) or
// null on Cancel.
public partial class ConnectionEditorViewModel : ObservableObject, IDialogViewModel<Connection?>
{
    private readonly Vault _vault;
    private readonly IFilePicker _filePicker;

    public event Action<Connection?>? CloseRequested;

    // Secrets are held here in plain text while the editor is open; Connection keeps
    // the stored (encrypted) values until Save encrypts these back into it.
    private string? _password;
    private string? _keyPassphrase;

    public Connection Connection { get; }
    // Mac is macOS Screen Sharing: a VNC connection (SessionFactory)
    public List<string> ProtocolOptions { get; } = new() { "SSH", "RDP", "VNC", "Mac" };
    public List<string> AuthOptions { get; } = new() { "Password", "Key File" };
    public bool ShowAuthTypeSelector => Protocol == "SSH";

    public ConnectionEditorViewModel(Vault vault, IFilePicker filePicker, Connection? connection = null)
    {
        _vault = vault;
        _filePicker = filePicker;
        _password = vault.DecryptOptional(connection?.Password);
        _keyPassphrase = vault.DecryptOptional(connection?.KeyPassphrase);

        Connection = connection != null
            ? new Connection
            {
                Id = connection.Id,
                Name = connection.Name,
                Host = connection.Host,
                Port = connection.Port,
                Protocol = connection.Protocol,
                Username = connection.Username,
                AuthType = connection.AuthType,
                Password = connection.Password,
                KeyFilePath = connection.KeyFilePath,
                KeyPassphrase = connection.KeyPassphrase,
                Notes = connection.Notes,
                SyncClipboard = connection.SyncClipboard,
                // Not shown in the editor yet (appearance.md, step 6), but carried
                // through, or saving an edit would clear them
                TerminalFont = connection.TerminalFont,
                TerminalFontSize = connection.TerminalFontSize,
                Scale = connection.Scale,
                DesktopWidth = connection.DesktopWidth,
                DesktopHeight = connection.DesktopHeight,
                ColourDepth = connection.ColourDepth,
                PictureQuality = connection.PictureQuality,
                GraphicsPipeline = connection.GraphicsPipeline,
                FolderId = connection.FolderId,
                Order = connection.Order
            }
            : new Connection { Protocol = "SSH", AuthType = "Password", Port = 22 };
    }

    public string Name
    {
        get => Connection.Name;
        set => SetProperty(Connection.Name, value, Connection, (c, v) => c.Name = v);
    }

    public string Host
    {
        get => Connection.Host;
        set => SetProperty(Connection.Host, value, Connection, (c, v) => c.Host = v);
    }

    public int Port
    {
        get => Connection.Port;
        set => SetProperty(Connection.Port, value, Connection, (c, v) => c.Port = v);
    }

    public string Protocol
    {
        get => Connection.Protocol;
        set
        {
            var oldDefault = DefaultPort(Connection.Protocol);
            if (SetProperty(Connection.Protocol, value, Connection, (c, v) => c.Protocol = v))
            {
                // Follow the protocol's default port unless the user chose their own.
                if (Port == 0 || Port == oldDefault)
                    Port = DefaultPort(value);


                // Auto-set AuthType if not SSH
                if (value != "SSH")
                    AuthType = "Password";

                OnPropertyChanged(nameof(ShowAuthTypeSelector));
                OnPropertyChanged(nameof(ShowClipboardOption));
                OnPropertyChanged(nameof(IsPasswordAuth));
                OnPropertyChanged(nameof(IsKeyAuth));
                RaiseAppearanceChanged();
            }
        }
    }

    public string Username
    {
        get => Connection.Username;
        set => SetProperty(Connection.Username, value, Connection, (c, v) => c.Username = v);
    }

    public string AuthType
    {
        get => Connection.AuthType;
        set
        {
            if (SetProperty(Connection.AuthType, value, Connection, (c, v) => c.AuthType = v))
            {
                OnPropertyChanged(nameof(IsPasswordAuth));
                OnPropertyChanged(nameof(IsKeyAuth));
            }
        }
    }

    public string? Password
    {
        get => _password;
        set => SetProperty(ref _password, value);
    }

    public string? KeyFilePath
    {
        get => Connection.KeyFilePath;
        set => SetProperty(Connection.KeyFilePath, value, Connection, (c, v) => c.KeyFilePath = v);
    }

    public string? KeyPassphrase
    {
        get => _keyPassphrase;
        set => SetProperty(ref _keyPassphrase, value);
    }

    public string? Notes
    {
        get => Connection.Notes;
        set => SetProperty(Connection.Notes, value, Connection, (c, v) => c.Notes = v);
    }

    public static int DefaultPort(string? protocol) => protocol switch
    {
        "SSH" => 22,
        "RDP" => 3389,
        "VNC" or "Mac" => 5900,
        _ => 0
    };

    public bool SyncClipboard
    {
        get => Connection.SyncClipboard;
        set => SetProperty(Connection.SyncClipboard, value, Connection, (c, v) => c.SyncClipboard = v);
    }

    // SSH has no remote clipboard: the terminal uses the local one
    public bool ShowClipboardOption => Protocol is "RDP" or "VNC" or "Mac";

    public bool IsPasswordAuth => AuthType == "Password";
    public bool IsKeyAuth => AuthType == "Key File";

    [RelayCommand]
    private async Task BrowseKeyFile()
    {
        if (await _filePicker.PickFileAsync("Select Private Key File") is string path)
            KeyFilePath = path;
    }

    [RelayCommand]
    private void Save()
    {
        Connection.Password = _vault.EncryptOptional(_password);
        Connection.KeyPassphrase = _vault.EncryptOptional(_keyPassphrase);
        Connection.LastUpdated = DateTime.UtcNow;
        CloseRequested?.Invoke(Connection);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(null);

    private bool SetProperty<T>(T oldValue, T newValue, Connection connection, Action<Connection, T> setter, [CallerMemberName] string? propertyName = null)
    {
        if (!EqualityComparer<T>.Default.Equals(oldValue, newValue))
        {
            setter(connection, newValue);
            OnPropertyChanged(propertyName);
            return true;
        }
        return false;
    }
}
