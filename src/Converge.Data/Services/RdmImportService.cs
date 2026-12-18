using System.Text.Json;
using Devolutions.Cryptography;
using ICSharpCode.SharpZipLib.Zip;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Converge.Data.Services
{
    public enum RdmImportStatus
    {
        Imported,
        // Not JSON, or JSON without RDM's "Connections" list
        NotAnRdmExport,
        // An encrypted export and the password does not open it
        WrongPassword
    }

    public enum RdmExportKind
    {
        Plain,
        // Encrypted with a password at export ("Encrypt with the master key")
        Encrypted,
        NotAnRdmExport
    }

    public enum RdmPasswordZipStatus
    {
        Opened,
        // Encrypted, and no password or the wrong one was given
        WrongPassword,
        // Not a zip, or no CSV in it with the columns RDM's vault CSV has
        NotAPasswordExport
    }

    // RDM's "Export vault (CSV)", saved as a zip, usually with a password (WinZip AES)
    public sealed record RdmPasswordZip(string Path, string? Password);

    // Skipped: entries of a kind Converge does not open (SFTP, web, credentials,
    // documents), or with no host. HadPasswords: the file holds RDM's scrambled
    // passwords, which anyone can unscramble - the reason to delete it.
    // PasswordsSet: connections given a password from the CSV zip. PasswordsNotMatched:
    // CSV rows with a password that matched no imported connection, or more than one.
    public sealed record RdmImportResult(
        RdmImportStatus Status, string? FolderName = null, int Connections = 0, int Folders = 0, int Skipped = 0, bool HadPasswords = false,
        int PasswordsSet = 0, int PasswordsNotMatched = 0);

    // One row of RDM's vault CSV: where the entry is, and its password
    internal sealed record RdmPasswordRow(string Group, string Name, string Host, string Password);

    // Brings in a Remote Desktop Manager vault exported as JSON (File --> Export
    // vault (.json)), plain or encrypted with a password. An encrypted export is
    // Devolutions Crypto's documented format, opened with Devolutions' own open
    // source library and the password the user typed at export; the connection
    // passwords inside stay RDM's own business. Everything lands in one top-level folder the
    // user names: an existing one with that name is used, otherwise it is created.
    // RDM's folders are rebuilt inside it, merging with folders of the same name
    // already there. SSH, RDP and VNC entries come across; the JSON's passwords
    // never do - RDM scrambles them with its own key, and Converge does not deal with that
    // (Decisions.md: Import from Remote Desktop Manager). The passwords can come
    // from a second file instead: RDM's "Export vault (CSV)" zip, which holds them
    // in plain text. It is read in memory, matched to the JSON entries on folder,
    // name and host, and each password goes into the database through the Vault.
    // One save, so the import lands whole or not at all.
    public sealed class RdmImportService
    {
        // RDM's ConnectionType numbers, as seen in its exports
        private const int RdpType = 1;
        private const int VncType = 4;
        private const int FolderType = 25;
        private const int SshType = 77;

        private readonly IDbContextFactory<ConvergeDbContext> _dbFactory;
        private readonly Vault _vault;
        private readonly ILogger _log;

        public const string DefaultFolderName = "Remote Desktop Manager";

        public RdmImportService(IDbContextFactory<ConvergeDbContext> dbFactory, Vault vault, ILogger<RdmImportService>? log = null)
        {
            _dbFactory = dbFactory;
            _vault = vault;
            _log = log ?? NullLogger<RdmImportService>.Instance;
        }

        // Whether the zip opens with this password (null: try it as unencrypted)
        // and holds RDM's vault CSV
        public RdmPasswordZipStatus CheckPasswordZip(string path, string? password) => ReadPasswordZip(path, password, out _);

        private static RdmPasswordZipStatus ReadPasswordZip(string path, string? password, out List<RdmPasswordRow> rows)
        {
            rows = [];
            ZipFile zip;
            try
            {
                zip = new ZipFile(path);
            }
            catch (ZipException)
            {
                return RdmPasswordZipStatus.NotAPasswordExport;
            }

            using (zip)
            {
                var entry = zip.Cast<ZipEntry>().FirstOrDefault(e => e.IsFile && e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase));
                if (entry is null)
                    return RdmPasswordZipStatus.NotAPasswordExport;
                if (entry.IsCrypted && password is null)
                    return RdmPasswordZipStatus.WrongPassword;
                zip.Password = password;

                string text;
                try
                {
                    using var reader = new StreamReader(zip.GetInputStream(entry));
                    text = reader.ReadToEnd();
                }
                catch (ZipException)
                {
                    return RdmPasswordZipStatus.WrongPassword;
                }

                return ParsePasswordCsv(text, rows) ? RdmPasswordZipStatus.Opened : RdmPasswordZipStatus.NotAPasswordExport;
            }
        }

        // RDM's vault CSV: a header row, then one row per entry. Only where the
        // entry is and its password are kept.
        private static bool ParsePasswordCsv(string text, List<RdmPasswordRow> rows)
        {
            var records = Csv(text);
            if (records.Count == 0)
                return false;

            var header = records[0];
            int Column(string name) => Array.FindIndex(header, h => SameName(h.Trim(), name));
            int group = Column("Group"), name = Column("Name"), host = Column("Host"), password = Column("CredentialPassword");
            if (group < 0 || name < 0 || host < 0 || password < 0)
                return false;

            string Field(string[] record, int index) => index < record.Length ? record[index].Trim() : string.Empty;
            foreach (var record in records.Skip(1))
            {
                var secret = Field(record, password);
                if (secret.Length > 0)
                    rows.Add(new RdmPasswordRow(GroupPath(Field(record, group)), Field(record, name), Field(record, host), secret));
            }
            return true;
        }

        // Comma-separated, fields in double quotes when they hold a comma, a quote
        // (doubled) or a line break
        private static List<string[]> Csv(string text)
        {
            var records = new List<string[]>();
            var fields = new List<string>();
            var field = new System.Text.StringBuilder();
            var quoted = false;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quoted)
                {
                    if (c != '"')
                        field.Append(c);
                    else if (i + 1 < text.Length && text[i + 1] == '"')
                        field.Append(text[++i]);
                    else
                        quoted = false;
                }
                else if (c == '"')
                    quoted = true;
                else if (c == ',')
                {
                    fields.Add(field.ToString());
                    field.Clear();
                }
                else if (c is '\r' or '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                        i++;
                    fields.Add(field.ToString());
                    field.Clear();
                    if (fields.Count > 1 || fields[0].Length > 0)
                        records.Add([.. fields]);
                    fields.Clear();
                }
                else
                    field.Append(c);
            }
            fields.Add(field.ToString());
            if (fields.Count > 1 || fields[0].Length > 0)
                records.Add([.. fields]);
            return records;
        }

        // "a\b", " a \ b \" and "a\\b" are the same folder
        private static string GroupPath(string? group) =>
            string.Join('\\', (group ?? "").Split('\\', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        // RDM encrypts an export with the password stretched over 10,000 rounds
        // (found 2026-11-05 against RDM 2026.2)
        public const uint ExportIterations = 10_000;

        // Devolutions Crypto's header: signature 0D 0C, then the data type
        private static readonly byte[] CryptoSignature = [0x0D, 0x0C];

        // Whether the file is a plain export, an encrypted one (ask for its
        // password), or neither. A plain export is only checked fully on import.
        public RdmExportKind Inspect(string path)
        {
            var text = File.ReadAllText(path).Trim();
            if (text.StartsWith('{') || text.StartsWith('['))
                return RdmExportKind.Plain;
            return Encrypted(text) is not null ? RdmExportKind.Encrypted : RdmExportKind.NotAnRdmExport;
        }

        // True when the password opens the encrypted export
        public bool PasswordOpens(string path, string password) =>
            Encrypted(File.ReadAllText(path).Trim()) is byte[] data && Decrypt(data, password) is not null;

        private static byte[]? Encrypted(string text)
        {
            var bytes = new byte[text.Length];
            return Convert.TryFromBase64String(text, bytes, out var length) && length > 8 && bytes.AsSpan(0, 2).SequenceEqual(CryptoSignature)
                ? bytes[..length]
                : null;
        }

        private static byte[]? Decrypt(byte[] data, string password)
        {
            try
            {
                return Managed.DecryptWithPassword(data, password, ExportIterations, null);
            }
            catch (DevolutionsCryptoException)
            {
                return null;
            }
        }

        // password: for an encrypted export, the one it was exported with.
        // passwordZip: RDM's vault CSV zip to take the connection passwords from;
        // checked first with CheckPasswordZip.
        public async Task<RdmImportResult> ImportAsync(string path, string folderName, string? password = null, RdmPasswordZip? passwordZip = null)
        {
            try
            {
                var result = await ImportFromAsync(path, folderName.Trim(), password, passwordZip);
                if (result.Status == RdmImportStatus.Imported)
                    _log.LogInformation("Imported {Connections} connections and {Folders} new folders from Remote Desktop Manager export {Path} into {Folder}; {Skipped} entries skipped; {PasswordsSet} passwords set from the CSV zip, {PasswordsNotMatched} not matched",
                        result.Connections, result.Folders, path, result.FolderName, result.Skipped, result.PasswordsSet, result.PasswordsNotMatched);
                else
                    _log.LogWarning("Nothing imported from {Path}: {Status}", path, result.Status);
                return result;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Import from Remote Desktop Manager export {Path} failed", path);
                throw;
            }
        }

        // The export, once imported - asked of the user, since it holds passwords
        public void DeleteExport(string path)
        {
            File.Delete(path);
            _log.LogInformation("Deleted Remote Desktop Manager export {Path}", path);
        }

        private async Task<RdmImportResult> ImportFromAsync(string path, string folderName, string? password, RdmPasswordZip? passwordZip)
        {
            if (string.IsNullOrWhiteSpace(folderName))
                throw new ArgumentException("The folder needs a name.", nameof(folderName));

            List<RdmPasswordRow>? passwords = null;
            if (passwordZip is not null)
            {
                var status = ReadPasswordZip(passwordZip.Path, passwordZip.Password, out var rows);
                if (status != RdmPasswordZipStatus.Opened)
                    throw new InvalidOperationException($"{System.IO.Path.GetFileName(passwordZip.Path)} could not be read: {status}.");
                passwords = rows;
            }

            var json = await File.ReadAllBytesAsync(path);
            if (Inspect(path) == RdmExportKind.Encrypted)
            {
                if (password is null || Decrypt(Encrypted(File.ReadAllText(path).Trim())!, password) is not byte[] plain)
                    return new RdmImportResult(RdmImportStatus.WrongPassword);
                json = plain;
            }

            JsonDocument document;
            try
            {
                // A UTF-8 byte order mark is skipped; JsonDocument would refuse it
                var start = json.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;
                document = JsonDocument.Parse(json.AsMemory(start));
            }
            catch (JsonException)
            {
                return new RdmImportResult(RdmImportStatus.NotAnRdmExport);
            }

            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("Connections", out var entries)
                    || entries.ValueKind != JsonValueKind.Array)
                    return new RdmImportResult(RdmImportStatus.NotAnRdmExport);

                return await AddAsync(entries, folderName, passwords);
            }
        }

        private async Task<RdmImportResult> AddAsync(JsonElement entries, string folderName, List<RdmPasswordRow>? passwords)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            // Every folder, tracked, so each one's Children is filled in and a
            // folder of the same name can be found and reused
            var allFolders = await db.Folders.ToListAsync();
            var lastOrders = await db.Connections
                .GroupBy(c => c.FolderId)
                .Select(g => new { FolderId = g.Key, Order = g.Max(c => c.Order) })
                .ToDictionaryAsync(g => g.FolderId ?? 0, g => g.Order);
            var nextOrder = new Dictionary<Folder, int>();

            var newFolders = 0;
            var top = allFolders.FirstOrDefault(f => f.ParentId == null && SameName(f.Name, folderName));
            if (top is null)
            {
                var lastRootOrder = allFolders.Where(f => f.ParentId == null).Select(f => (int?)f.Order).Max() ?? -1;
                top = new Folder { Name = folderName, Order = lastRootOrder + 1 };
                db.Folders.Add(top);
                newFolders++;
            }

            Folder FolderAt(string? group)
            {
                var folder = top;
                foreach (var part in (group ?? "").Split('\\', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var child = folder.Children.FirstOrDefault(f => SameName(f.Name, part));
                    if (child is null)
                    {
                        child = new Folder { Name = part, Order = folder.Children.Select(f => (int?)f.Order).Max() + 1 ?? 0 };
                        folder.Children.Add(child);
                        newFolders++;
                    }
                    folder = child;
                }
                return folder;
            }

            int NextOrder(Folder folder)
            {
                if (!nextOrder.TryGetValue(folder, out var order))
                    order = folder.Id != 0 && lastOrders.TryGetValue(folder.Id, out var last) ? last + 1 : 0;
                nextOrder[folder] = order + 1;
                return order;
            }

            var connections = 0;
            var skipped = 0;
            var hadPasswords = false;
            var imported = new List<(string Group, string Name, Connection Connection)>();
            foreach (var entry in entries.EnumerateArray())
            {
                hadPasswords |= HoldsPassword(entry);
                var type = Number(entry, "ConnectionType");
                var group = Text(entry, "Group");

                if (type == FolderType)
                {
                    FolderAt(group);
                    continue;
                }

                var connection = type switch
                {
                    SshType => Ssh(entry),
                    RdpType => Rdp(entry),
                    VncType => Vnc(entry),
                    _ => null
                };
                if (connection is null)
                {
                    skipped++;
                    continue;
                }

                var folder = FolderAt(group);
                connection.Order = NextOrder(folder);
                folder.Connections.Add(connection);
                connections++;
                imported.Add((GroupPath(group), Text(entry, "Name") ?? "", connection));
            }

            var (set, notMatched) = passwords is null ? (0, 0) : FillPasswords(imported, passwords);
            await db.SaveChangesAsync();
            return new RdmImportResult(RdmImportStatus.Imported, top.Name, connections, newFolders, skipped, hadPasswords, set, notMatched);
        }

        // Each CSV row goes to the one imported connection with the same folder and
        // name, and the same host when the row gives one ("host:port" allowed).
        // A row matching none or several, or two rows matching the same connection,
        // sets nothing: a wrong password is worse than being asked for it.
        private (int Set, int NotMatched) FillPasswords(List<(string Group, string Name, Connection Connection)> imported, List<RdmPasswordRow> rows)
        {
            var claims = new Dictionary<Connection, List<RdmPasswordRow>>();
            var notMatched = 0;
            foreach (var row in rows)
            {
                var rowHost = row.Host.Length == 0 ? null : SplitHostPort(row.Host, 0).Host;
                var candidates = imported
                    .Where(i => SameName(i.Group, row.Group) && SameName(i.Name, row.Name) && (rowHost is null || SameName(i.Connection.Host, rowHost)))
                    .Select(i => i.Connection)
                    .ToList();
                if (candidates.Count != 1)
                {
                    notMatched++;
                    continue;
                }
                if (!claims.TryGetValue(candidates[0], out var list))
                    claims[candidates[0]] = list = [];
                list.Add(row);
            }

            var set = 0;
            foreach (var (connection, list) in claims)
            {
                if (list.Count != 1)
                {
                    notMatched += list.Count;
                    continue;
                }
                connection.Password = _vault.EncryptOptional(list[0].Password);
                set++;
            }
            return (set, notMatched);
        }

        // SSH: the "Terminal" block holds host, port, user name, and the key file
        private static Connection? Ssh(JsonElement entry)
        {
            if (!entry.TryGetProperty("Terminal", out var terminal) || Text(terminal, "Host") is not string host)
                return null;

            var keyFile = Text(terminal, "PrivateKeyFileName");
            return new Connection
            {
                Name = NameOf(entry, host),
                Host = host,
                Port = Number(terminal, "HostPort") is int port and > 0 ? port : 22,
                Protocol = "SSH",
                Username = Text(terminal, "Username") ?? string.Empty,
                AuthType = keyFile is null ? "Password" : "Key File",
                KeyFilePath = keyFile
            };
        }

        // RDP: the host is in "Url", with ":port" on the end when not 3389; the
        // "RDP" block holds the user name and domain, which Converge keeps as
        // DOMAIN\user (RdpSession.SplitUser)
        private static Connection? Rdp(JsonElement entry)
        {
            if (Text(entry, "Url") is not string url)
                return null;

            var (host, port) = SplitHostPort(url, 3389);
            string? user = null, domain = null;
            if (entry.TryGetProperty("RDP", out var rdp))
            {
                user = Text(rdp, "UserName");
                domain = Text(rdp, "Domain");
            }
            return new Connection
            {
                Name = NameOf(entry, host),
                Host = host,
                Port = port,
                Protocol = "RDP",
                Username = user is null ? string.Empty : domain is null ? user : $@"{domain}\{user}",
                AuthType = "Password"
            };
        }

        // VNC: the "VNC" block holds the host and, for servers that log in with an
        // account (Apple's Screen Sharing), the user name as "MsUser"
        private static Connection? Vnc(JsonElement entry)
        {
            if (!entry.TryGetProperty("VNC", out var vnc) || Text(vnc, "Host") is not string text)
                return null;

            var (host, port) = SplitHostPort(text, Number(vnc, "Port") is int p and > 0 ? p : 5900);
            return new Connection
            {
                Name = NameOf(entry, host),
                Host = host,
                Port = port,
                Protocol = "VNC",
                Username = Text(vnc, "MsUser") ?? string.Empty,
                AuthType = "Password"
            };
        }

        // "host", "host:port", "[ipv6]" or "[ipv6]:port"; a bare IPv6 address has no port
        public static (string Host, int Port) SplitHostPort(string text, int defaultPort)
        {
            if (text.StartsWith('['))
            {
                var close = text.IndexOf(']');
                if (close > 0)
                {
                    var host = text[1..close];
                    var rest = text[(close + 1)..];
                    return (host, rest.StartsWith(':') && int.TryParse(rest[1..], out var p) && p > 0 ? p : defaultPort);
                }
                return (text, defaultPort);
            }

            var colon = text.IndexOf(':');
            if (colon > 0 && colon == text.LastIndexOf(':') && int.TryParse(text[(colon + 1)..], out var port) && port > 0)
                return (text[..colon], port);
            return (text, defaultPort);
        }

        // Any "SafePassword" anywhere in the entry, its password history included
        private static bool HoldsPassword(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject().Any(p =>
                (p.Name == "SafePassword" && p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Length > 0)
                || HoldsPassword(p.Value)),
            JsonValueKind.Array => element.EnumerateArray().Any(HoldsPassword),
            _ => false
        };

        private static string NameOf(JsonElement entry, string host) => Text(entry, "Name") ?? host;

        private static string? Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && value.GetString() is string text && !string.IsNullOrWhiteSpace(text)
                ? text.Trim()
                : null;

        private static int? Number(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : null;

        private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
