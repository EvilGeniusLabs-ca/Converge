using Converge.Data;
using Converge.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace Converge.Tests;

// Import from a Remote Desktop Manager vault exported as unencrypted JSON. The
// sample is made up, shaped like a real RDM 2026.2 export.
public sealed class RdmImportTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly RdmImportService _import;
    private readonly Vault _vault = new(iterations: 1_000);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N"));

    public RdmImportTests()
    {
        Directory.CreateDirectory(_folder);
        using (var db = _database.CreateDbContext())
            _vault.Create(db, "master");
        _import = new RdmImportService(_database, _vault);
    }

    public void Dispose()
    {
        _database.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    public const string Sample = """
        {
          "Connections": [
            { "ConnectionType": 25, "Group": "Servers", "ID": "1", "Name": "Servers" },
            { "ConnectionType": 25, "Group": "Empty", "ID": "2", "Name": "Empty" },
            { "ConnectionType": 77, "Group": "Servers", "ID": "3", "Name": "web",
              "Terminal": { "Host": "web.example", "Username": "admin", "SafePassword": "c2NyYW1ibGVk" } },
            { "ConnectionType": 77, "Group": "Servers\\Linux", "ID": "4", "Name": "nas",
              "Terminal": { "Host": "nas.example", "HostPort": 60022, "PrivateKeyFileName": "C:\\Users\\me\\.ssh\\id_rsa", "PrivateKeyType": 1, "Username": "me" } },
            { "ConnectionType": 1, "Group": "Windows", "ID": "5", "Name": "desk", "Url": "desk.example:3390", "ScreenSize": 1,
              "RDP": { "Domain": "corp", "UserName": "me" } },
            { "ConnectionType": 1, "ID": "6", "Name": "top", "Url": "top.example", "RDP": { "UserName": "local" } },
            { "ConnectionType": 4, "ID": "9", "Name": "mac", "VNC": { "Host": "mac.example", "MsUser": "macuser", "SafePassword": "c2NyYW1ibGVk" } },
            { "ConnectionType": 4, "ID": "10", "Name": "pi", "VNC": { "Host": "pi.example", "Port": 5902 } },
            { "ConnectionType": 96, "Group": "Servers", "ID": "7", "Name": "files", "Ftp": { "Host": "files.example", "Port": 22 } },
            { "ConnectionType": 77, "Group": "Servers", "ID": "8", "Name": "no host", "Terminal": { "PrivateKeyPromptForPassPhrase": false } }
          ],
          "DatabaseID": "d",
          "Version": 2
        }
        """;

    private string Write(string json, string name = "export.json")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, json);
        return path;
    }

    private async Task<ConnectionTree> TreeAsync() => await new ConnectionService(_database).GetTreeAsync();

    private static FolderNode Folder(IEnumerable<FolderNode> folders, string name) =>
        folders.Single(f => f.Folder.Name == name);

    [Fact]
    public async Task Folders_and_ssh_and_rdp_land_in_a_new_folder_of_the_given_name()
    {
        var result = await _import.ImportAsync(Write(Sample), "RDM");

        Assert.Equal(RdmImportStatus.Imported, result.Status);
        Assert.Equal("RDM", result.FolderName);
        Assert.Equal(6, result.Connections);
        Assert.Equal(5, result.Folders); // RDM, Servers, Empty, Linux, Windows
        Assert.Equal(2, result.Skipped); // the SFTP entry and the one with no host
        Assert.True(result.HadPasswords);

        var top = Folder((await TreeAsync()).Folders, "RDM");
        Assert.Equal(["Servers", "Empty", "Windows"], top.Folders.Select(f => f.Folder.Name));
        Assert.Empty(Folder(top.Folders, "Empty").Connections);

        var web = Folder(top.Folders, "Servers").Connections.Single();
        Assert.Equal(("web", "web.example", 22, "SSH", "admin", "Password"), (web.Name, web.Host, web.Port, web.Protocol, web.Username, web.AuthType));
        Assert.Null(web.Password);

        var nas = Folder(Folder(top.Folders, "Servers").Folders, "Linux").Connections.Single();
        Assert.Equal((60022, "Key File", @"C:\Users\me\.ssh\id_rsa"), (nas.Port, nas.AuthType, nas.KeyFilePath));

        var desk = Folder(top.Folders, "Windows").Connections.Single();
        Assert.Equal(("desk.example", 3390, "RDP", @"corp\me"), (desk.Host, desk.Port, desk.Protocol, desk.Username));

        Assert.Equal(["top", "mac", "pi"], top.Connections.Select(c => c.Name));
        var plain = top.Connections[0];
        Assert.Equal(("top.example", 3389, "local"), (plain.Host, plain.Port, plain.Username));
        var mac = top.Connections[1];
        Assert.Equal(("mac.example", 5900, "VNC", "macuser"), (mac.Host, mac.Port, mac.Protocol, mac.Username));
        Assert.Null(mac.Password);
        Assert.Equal(5902, top.Connections[2].Port);
    }

    [Fact]
    public async Task An_existing_top_level_folder_is_used_and_its_folders_merged()
    {
        var connections = new ConnectionService(_database);
        var rdm = await connections.CreateFolderAsync("Work", null);
        var servers = await connections.CreateFolderAsync("servers", rdm);
        await connections.AddConnectionAsync(new Connection { Name = "old", Host = "old.example", Protocol = "SSH", FolderId = servers });

        var result = await _import.ImportAsync(Write(Sample), "work");

        Assert.Equal("Work", result.FolderName);
        Assert.Equal(3, result.Folders); // Empty, Linux, Windows - Work and servers already there
        var tree = await TreeAsync();
        var work = Assert.Single(tree.Folders);
        var merged = Folder(work.Folders, "servers");
        Assert.Equal(["old", "web"], merged.Connections.Select(c => c.Name));
        Assert.Equal([0, 1], merged.Connections.Select(c => c.Order));
    }

    [Fact]
    public async Task A_new_folder_goes_after_the_existing_top_level_folders()
    {
        await new ConnectionService(_database).CreateFolderAsync("Mine", null);

        await _import.ImportAsync(Write(Sample), "RDM");

        Assert.Equal(["Mine", "RDM"], (await TreeAsync()).Folders.Select(f => f.Folder.Name));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("""{ "Something": [] }""")]
    [InlineData("""[ 1, 2 ]""")]
    public async Task Anything_but_an_unencrypted_export_is_refused_and_nothing_added(string json)
    {
        var result = await _import.ImportAsync(Write(json), "RDM");

        Assert.Equal(RdmImportStatus.NotAnRdmExport, result.Status);
        Assert.True((await TreeAsync()).IsEmpty);
    }

    [Fact]
    public async Task An_export_without_credentials_says_it_held_no_passwords()
    {
        var json = """{ "Connections": [ { "ConnectionType": 77, "Name": "a", "Terminal": { "Host": "a.example" } } ] }""";

        var result = await _import.ImportAsync(Write(json), "RDM");

        Assert.False(result.HadPasswords);
        Assert.Equal(1, result.Connections);
    }

    [Theory]
    [InlineData("host", "host", 3389)]
    [InlineData("host:3390", "host", 3390)]
    [InlineData("10.0.0.5:4000", "10.0.0.5", 4000)]
    [InlineData("[fe80::1]:3390", "fe80::1", 3390)]
    [InlineData("[fe80::1]", "fe80::1", 3389)]
    [InlineData("fe80::1", "fe80::1", 3389)]
    public void Host_and_port_are_split(string text, string host, int port) =>
        Assert.Equal((host, port), RdmImportService.SplitHostPort(text, 3389));

    // Encrypted the way RDM does it: Devolutions Crypto, the export password
    // stretched over 10,000 rounds, written as base64
    public static string Encrypted(string json, string password) =>
        Devolutions.Cryptography.Managed.EncryptWithPasswordAsBase64String(json, password, RdmImportService.ExportIterations)
        ?? throw new InvalidOperationException("Encryption returned nothing.");

    [Fact]
    public void Inspect_tells_plain_encrypted_and_other_files_apart()
    {
        Assert.Equal(RdmExportKind.Plain, _import.Inspect(Write(Sample)));
        Assert.Equal(RdmExportKind.Encrypted, _import.Inspect(Write(Encrypted(Sample, "secret"), "enc.json")));
        Assert.Equal(RdmExportKind.NotAnRdmExport, _import.Inspect(Write("not json at all", "other.json")));
        Assert.Equal(RdmExportKind.NotAnRdmExport, _import.Inspect(Write(Convert.ToBase64String(new byte[64]), "zeros.json")));
    }

    [Fact]
    public async Task An_encrypted_export_opens_with_its_password_and_imports_the_same()
    {
        var path = Write(Encrypted(Sample, "secret"), "enc.json");

        Assert.False(_import.PasswordOpens(path, "wrong"));
        Assert.True(_import.PasswordOpens(path, "secret"));

        var result = await _import.ImportAsync(path, "RDM", "secret");

        Assert.Equal(RdmImportStatus.Imported, result.Status);
        Assert.Equal(6, result.Connections);
        Assert.Equal(5, result.Folders);
    }

    [Fact]
    public async Task An_encrypted_export_with_the_wrong_password_adds_nothing()
    {
        var path = Write(Encrypted(Sample, "secret"), "enc.json");

        Assert.Equal(RdmImportStatus.WrongPassword, (await _import.ImportAsync(path, "RDM", "wrong")).Status);
        Assert.Equal(RdmImportStatus.WrongPassword, (await _import.ImportAsync(path, "RDM")).Status);
        Assert.True((await TreeAsync()).IsEmpty);
    }

    [Fact]
    public async Task A_plain_export_with_a_byte_order_mark_is_read()
    {
        var path = Path.Combine(_folder, "bom.json");
        File.WriteAllText(path, Sample, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Assert.Equal(RdmImportStatus.Imported, (await _import.ImportAsync(path, "RDM")).Status);
    }

    // RDM's "Export vault (CSV)" for the sample: one row per entry, passwords in
    // plain text. A credential entry matches no connection; pi has two rows, so
    // neither is used; top has no password.
    public const string PasswordCsv = """
        ConnectionType,ConnectionSubType,SubMode,Name,Group,Description,Keywords,Expiration,Parent,OTPSecret,Host,Port,CredentialUserName,CredentialDomain,CredentialPassword,OpenInConsole,WebUrl
        SSHShell,,,web,Servers,,,,,,web.example,22,admin,,pw-web,,
        SSHShell,,,nas,Servers\Linux,"a, description",,,,,nas.example,60022,me,,"a,b""c",,
        RDPConfigured,,,desk,Windows,,,,,,desk.example:3390,3390,me,corp,pw-desk,False,
        RDPConfigured,,,top,,,,,,,top.example,,local,,,False,
        VNC,,,mac,,,,,,,mac.example,,macuser,,pw-mac,,
        VNC,,,pi,,,,,,,pi.example,5902,,,pw-pi-1,,
        VNC,,,pi,,,,,,,pi.example,5902,,,pw-pi-2,,
        Credential,,,shared cred,Servers,,,,,,,,someone,,pw-cred,,

        """;

    // Zipped as RDM does it with a password: WinZip AES-256. No password: a plain zip.
    internal static void WriteZip(string path, string csv, string? password, string entryName = "entrylist.csv")
    {
        using var zip = new ICSharpCode.SharpZipLib.Zip.ZipOutputStream(File.Create(path));
        zip.Password = password;
        var entry = new ICSharpCode.SharpZipLib.Zip.ZipEntry(entryName);
        if (password is not null)
            entry.AESKeySize = 256;
        zip.PutNextEntry(entry);
        var bytes = System.Text.Encoding.UTF8.GetBytes(csv);
        zip.Write(bytes, 0, bytes.Length);
        zip.CloseEntry();
    }

    private string Zip(string csv, string? password, string name = "passwords.zip", string entryName = "entrylist.csv")
    {
        var path = Path.Combine(_folder, name);
        WriteZip(path, csv, password, entryName);
        return path;
    }

    [Fact]
    public async Task Passwords_from_the_csv_zip_go_to_the_matching_connections_encrypted()
    {
        var zip = Zip(PasswordCsv, "zip secret");

        var result = await _import.ImportAsync(Write(Sample), "RDM", passwordZip: new RdmPasswordZip(zip, "zip secret"));

        Assert.Equal(4, result.PasswordsSet); // web, nas, desk, mac
        Assert.Equal(3, result.PasswordsNotMatched); // pi twice, the credential entry
        await using var db = _database.CreateDbContext();
        var stored = await db.Connections.ToDictionaryAsync(c => c.Name, c => c.Password, TestContext.Current.CancellationToken);
        Assert.NotEqual("pw-web", stored["web"]);
        Assert.Equal("pw-web", _vault.DecryptOptional(stored["web"]));
        Assert.Equal("a,b\"c", _vault.DecryptOptional(stored["nas"]));
        Assert.Equal("pw-desk", _vault.DecryptOptional(stored["desk"]));
        Assert.Equal("pw-mac", _vault.DecryptOptional(stored["mac"]));
        Assert.Null(stored["pi"]);
        Assert.Null(stored["top"]);
    }

    [Fact]
    public async Task A_csv_row_whose_host_differs_sets_no_password()
    {
        var csv = PasswordCsv.Replace("web.example,22", "other.example,22");

        var result = await _import.ImportAsync(Write(Sample), "RDM", passwordZip: new RdmPasswordZip(Zip(csv, null), null));

        Assert.Equal(3, result.PasswordsSet);
        await using var db = _database.CreateDbContext();
        Assert.Null((await db.Connections.SingleAsync(c => c.Name == "web", TestContext.Current.CancellationToken)).Password);
    }

    [Fact]
    public void A_password_zip_opens_only_with_its_password_and_only_when_it_holds_the_vault_csv()
    {
        var zip = Zip(PasswordCsv, "zip secret");
        Assert.Equal(RdmPasswordZipStatus.WrongPassword, _import.CheckPasswordZip(zip, null));
        Assert.Equal(RdmPasswordZipStatus.WrongPassword, _import.CheckPasswordZip(zip, "wrong"));
        Assert.Equal(RdmPasswordZipStatus.Opened, _import.CheckPasswordZip(zip, "zip secret"));

        Assert.Equal(RdmPasswordZipStatus.Opened, _import.CheckPasswordZip(Zip(PasswordCsv, null, "plain.zip"), null));
        Assert.Equal(RdmPasswordZipStatus.NotAPasswordExport, _import.CheckPasswordZip(Write(Sample), null));
        Assert.Equal(RdmPasswordZipStatus.NotAPasswordExport, _import.CheckPasswordZip(Zip("a,b\n1,2\n", null, "other.zip"), null));
        Assert.Equal(RdmPasswordZipStatus.NotAPasswordExport, _import.CheckPasswordZip(Zip(PasswordCsv, null, "notcsv.zip", "readme.txt"), null));
    }

    [Fact]
    public void Delete_removes_the_export()
    {
        var path = Write(Sample);

        _import.DeleteExport(path);

        Assert.False(File.Exists(path));
    }
}
