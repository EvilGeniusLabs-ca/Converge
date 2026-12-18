using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Converge;
using Converge.Data;
using Converge.Data.Services;
using Converge.Models;
using Converge.Services;
using Converge.Sessions;
using Converge.ViewModels;
using Converge.Views;
using Microsoft.Extensions.Logging.Abstractions;

namespace Harness;

public static class Entry
{
    public static string Out = "";
    public static string Work = "";

    [STAThread]
    public static int Main(string[] args)
    {
        Out = args[0];
        Work = args[1];
        Directory.CreateDirectory(Out);
        Directory.CreateDirectory(Work);

        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .SetupWithoutStarting();

        var cts = new CancellationTokenSource();
        int code = 0;
        Dispatcher.UIThread.Post(async () =>
        {
            try { await Shots.RunAsync(); }
            catch (Exception ex) { Console.Error.WriteLine(ex); code = 1; }
            finally { cts.Cancel(); }
        });
        Dispatcher.UIThread.MainLoop(cts.Token);
        return code;
    }
}

public static class Shots
{
    static readonly string[] Themes = ["dark", "light"];

    static void SetTheme(string t) =>
        Application.Current!.RequestedThemeVariant = t == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    static async Task Pump(int ms = 150)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
    }

    static async Task Capture(TopLevel w, string name)
    {
        await Pump(300);
        var frame = w.CaptureRenderedFrame();
        if (frame is null) { Console.Error.WriteLine("no frame " + name); return; }
        var path = Path.Combine(Entry.Out, name + ".png");
        using (var file = File.Create(path))
            frame.Save(file, PngBitmapEncoderOptions.Default);
        Console.WriteLine($"{name}: {frame.PixelSize.Width}x{frame.PixelSize.Height}");
    }

    static async Task ShowAndCapture(Window w, string baseName)
    {
        foreach (var t in Themes)
        {
            SetTheme(t);
            w.Show();
            await Pump(200);
            // A real desktop window never goes below its minimum size; headless does
            var size = w.ClientSize;
            if (size.Width < w.MinWidth || size.Height < w.MinHeight)
            {
                w.SizeToContent = SizeToContent.Manual;
                w.Width = Math.Max(size.Width, w.MinWidth);
                w.Height = Math.Max(size.Height, w.MinHeight);
            }
            await Capture(w, $"{baseName}-{t}");
        }
        w.Close();
    }

    public static async Task RunAsync()
    {
        // Every screen comes from a fresh encrypted database under the scratch folder
        var vault = new Vault(iterations: 1_000);

        // 01: first-run create master password
        {
            var (factory, file) = NewDb(fresh: true);
            var store = new VaultStore(factory, vault, file);
            var vm = new CreatePasswordViewModel(store, changing: false);
            await ShowAndCapture(new CreatePasswordWindow { DataContext = vm }, "01-create-master-password");
        }

        // 02: main window, first run, empty
        {
            var (factory, file) = NewDb(fresh: true);
            var dialogs = new FakeDialogs { NewMasterPassword = "demo password" };
            var vm = MainVm(factory, file, vault, dialogs, new DemoFactory());
            var w = new MainWindow { DataContext = vm, Width = 1400, Height = 900 };
            await ShowAndCapture(w, "02-main-empty");
        }

        // 03: connection editor, new SSH
        {
            var w = new ConnectionEditorWindow();
            var editor = new ConnectionEditorViewModel(vault, new WindowFilePicker(w), null);
            editor.UseFonts(FixedWidthFonts.Installed);
            w.DataContext = editor;
            await ShowAndCapture(w, "03-editor-new-ssh");
        }

        // 04: connection password prompt
        {
            var w = new PromptDialog("Connect to web-01", "Password for deploy@10.0.0.21:", hideInput: true, offerRemember: true);
            await ShowAndCapture(w, "04-connection-password");
        }

        // 05/06: main window with data, sessions
        var (mf, mfile) = NewDb(fresh: true);
        var mdialogs = new FakeDialogs { NewMasterPassword = "demo password" };
        var mvm = MainVm(mf, mfile, vault, mdialogs, new DemoFactory());
        await new VaultStore(mf, vault, mfile).CreateAsyncShim("demo password");
        var ids = await Seed(mf);
        var main = new MainWindow { DataContext = mvm, Width = 1400, Height = 900 };
        SetTheme("dark");
        main.Show();
        await Pump(500);
        // open three sessions
        foreach (var name in new[] { "Office PC", "build-box", "web-01" })
        {
            mvm.SelectedItem = Find(mvm.ConnectionTreeItems, name);
            await mvm.ConnectCommand.ExecuteAsync(null);
            await Pump(200);
        }
        mvm.SelectedItem = Find(mvm.ConnectionTreeItems, "web-01");
        mvm.SessionManager.ActiveSession = mvm.SessionManager.Sessions.First(s => s.Title == "web-01");
        await Pump(300);
        foreach (var t in Themes) { SetTheme(t); await Capture(main, $"05-main-sessions-{t}"); }

        mvm.SessionManager.ActiveSession = mvm.SessionManager.Sessions.First(s => s.Title == "build-box");
        mvm.SelectedItem = Find(mvm.ConnectionTreeItems, "build-box");
        await Pump(300);
        foreach (var t in Themes) { SetTheme(t); await Capture(main, $"06-main-session-failed-{t}"); }

        mvm.SessionManager.ActiveSession = mvm.SessionManager.Sessions.First(s => s.Title == "Office PC");
        mvm.SelectedItem = Find(mvm.ConnectionTreeItems, "Office PC");
        await Pump(300);
        foreach (var t in Themes) { SetTheme(t); await Capture(main, $"07-main-rdp-tab-{t}"); }

        // 08: editor for an RDP connection (display and quality)
        {
            var office = Find(mvm.ConnectionTreeItems, "Office PC")!.Connection!;
            var w = new ConnectionEditorWindow();
            var editor = new ConnectionEditorViewModel(vault, new WindowFilePicker(w), office);
            editor.UseFonts(FixedWidthFonts.Installed);
            w.DataContext = editor;
            await ShowAndCapture(w, "08-editor-rdp-display");
        }

        // 09: connection information window
        {
            var clock = new Clock();
            var stats = new StreamStats("Office PC", NullLogger.Instance, clock, () => TimeSpan.Zero);
            var office = Find(mvm.ConnectionTreeItems, "Office PC")!.Connection!;
            var session = new MeasuredSession(office, stats);
            await session.ConnectAsync();
            var rnd = new Random(7);
            var cpu = TimeSpan.Zero;
            for (int i = 0; i < 12; i++)
            {
                stats.Received(rnd.Next(300_000, 1_400_000));
                for (int f = 0; f < rnd.Next(20, 45); f++) stats.Drawn();
                stats.Format("H.264 (AVC 4:2:0)", rnd.Next(20, 40));
                if (i % 3 == 0) stats.Format("Planar", 2);
                clock.Advance(TimeSpan.FromSeconds(1));
                stats.Tick();
            }
            var info = new ConnectionInfoViewModel(session, session);
            var w = new ConnectionInfoWindow { DataContext = info };
            await ShowAndCapture(w, "09-connection-info");
        }

        // 10: settings
        await ShowAndCapture(new SettingsWindow { DataContext = new SettingsViewModel(new AppSettings(LogDetail.Info, 14)) }, "10-settings");

        // 11: about
        await ShowAndCapture(new AboutWindow { DataContext = new AboutViewModel(new FakeLinks(), () => Task.CompletedTask, new SilentMusic()) }, "11-about");

        // 12: third-party notices
        await ShowAndCapture(new ThirdPartyNoticesWindow { DataContext = new ThirdPartyNoticesViewModel(ThirdPartyNotices.Load(), new FakeLinks()) }, "12-third-party-notices");

        // 13: move to folder
        {
            var folders = new List<FolderChoice>
            {
                new("(Top level)", null), new("Production", 1), new("Office", 2), new("Lab", 3), new("Lab / Pi cluster", 4),
            };
            var vm = new MoveToFolderViewModel("Move 'web-01' to:", folders);
            await ShowAndCapture(new MoveToFolderWindow { DataContext = vm }, "13-move-to-folder");
        }

        // 14-17: confirm, notice and prompt boxes. DialogService builds the first two in
        // code and needs a desktop lifetime, which cannot be set here; copied verbatim.
        // Driven through the main window's view model, so the words are the app's own
        mvm.SelectedItem = Find(mvm.ConnectionTreeItems, "web-01");
        await mvm.DeleteConnectionCommand.ExecuteAsync(null);
        await ShowAndCapture(Confirm(mdialogs.LastConfirm!, mdialogs.LastConfirmButtons), "14-confirm-delete-connection");
        mvm.SelectedItem = Find(mvm.ConnectionTreeItems, "Lab");
        await mvm.DeleteFolderCommand.ExecuteAsync(null);
        await ShowAndCapture(Confirm(mdialogs.LastConfirm!, mdialogs.LastConfirmButtons), "15-confirm-delete-folder");
        mdialogs.SaveAnswer = Path.Combine(Entry.Work, "missing-folder", "converge-backup-2026-12-18.zip");
        await mvm.BackupCommand.ExecuteAsync(null);
        await ShowAndCapture(Notice(mdialogs.LastMessage!, mdialogs.LastMessageTitle!), "16-notice-error");
        mvm.SelectedItem = Find(mvm.ConnectionTreeItems, "Production");
        await mvm.CreateFolderCommand.ExecuteAsync(null);
        await ShowAndCapture(new PromptDialog(mdialogs.LastPromptTitle!, mdialogs.LastPrompt!), "17-prompt-create-folder");
        mvm.SelectedItem = null;
        await mvm.CreateFolderCommand.ExecuteAsync(null);
        await ShowAndCapture(new PromptDialog(mdialogs.LastPromptTitle!, mdialogs.LastPrompt!), "17b-prompt-create-folder-top");

        // 18: unlock with wrong password
        {
            var (factory, file) = NewDb(fresh: true);
            var store = new VaultStore(factory, vault, file);
            var vm = new EnterPasswordViewModel(store) { Error = "Incorrect password. Please try again." };
            await ShowAndCapture(new EnterPasswordWindow { DataContext = vm }, "18-unlock-wrong-password");
        }
        // 19: create master password with mismatch error
        {
            var (factory, file) = NewDb(fresh: true);
            var store = new VaultStore(factory, vault, file);
            var vm = new CreatePasswordViewModel(store, changing: false) { NewPassword = "correct horse", ConfirmPassword = "correct hose", Error = "Passwords do not match." };
            await ShowAndCapture(new CreatePasswordWindow { DataContext = vm }, "19-create-master-password-mismatch");
        }
        // 20: change master password (same window, change wording)
        {
            var (factory, file) = NewDb(fresh: true);
            var store = new VaultStore(factory, vault, file);
            var vm = new CreatePasswordViewModel(store, changing: true);
            await ShowAndCapture(new CreatePasswordWindow { DataContext = vm }, "20-change-master-password");
        }

        // 21: settings as on a Mac, with the Keyboard section (for the manual)
        await ShowAndCapture(new SettingsWindow
        {
            DataContext = new SettingsViewModel(new AppSettings(LogDetail.Info, 14)) { ShowKeyboard = true, ShowCommandKey = true }
        }, "21-settings-keyboard-mac");

        // 22: the notice when system keys cannot be taken, in the Mac's words
        await ShowAndCapture(SystemKeysNotice(KeyboardSettings.MacMessage), "22-system-keys-notice");

        // 23: first connection to an SSH server, in the app's own words
        await ShowAndCapture(Confirm(SessionPrompts.Message(new HostKeyCheck("10.0.0.21", 22, "ssh-ed25519",
            "Xq3mJ7d2Lw9pT4vB8nK1sF6hR0yC5eA2uZ7gW3oQ9iM", HostKeyStatus.New, null))), "23-trust-host-key");
    }

    // Copied from DialogService.ShowNoticeAsync
    static Window SystemKeysNotice(string message)
    {
        var dialog = new Window { Width = 440, SizeToContent = SizeToContent.Height, CanResize = false, Title = "System keys", WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var dontShow = new CheckBox { Content = "Don't show this again" };
        var ok = new Button { Content = "OK", Width = 80, IsDefault = true, IsCancel = true, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, dontShow, ok } };
        return dialog;
    }

    // Copied from DialogService.ConfirmAsync (after the fixes)
    static Window Confirm(string message, ConfirmButtons? buttons = null)
    {
        buttons ??= ConfirmButtons.YesNo;
        var dialog = new Window { Width = 420, SizeToContent = SizeToContent.Height, CanResize = false, Title = buttons.Title, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var confirm = new Button { Content = buttons.Confirm, MinWidth = 80, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsDefault = !buttons.Destructive };
        var cancel = new Button { Content = buttons.Cancel, MinWidth = 80, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsCancel = true, IsDefault = buttons.Destructive };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Spacing = 8, Children = { confirm, cancel } }
            }
        };
        dialog.Opened += (_, _) => (buttons.Destructive ? cancel : confirm).Focus();
        return dialog;
    }

    // Copied from DialogService.ShowMessageAsync (after the fixes)
    static Window Notice(string message, string title = "Notice")
    {
        var dialog = new Window { Width = 420, SizeToContent = SizeToContent.Height, CanResize = false, Title = title, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, IsDefault = true, IsCancel = true };
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 16, Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, ok } };
        dialog.Opened += (_, _) => ok.Focus();
        return dialog;
    }

    static async Task DialogShot(ClassicDesktopStyleApplicationLifetime life, Func<Task> open, string name)
    {
        foreach (var t in Themes)
        {
            SetTheme(t);
            var before = life.Windows.ToList();
            var task = open();
            await Pump(400);
            var dlg = life.Windows.Except(before).OfType<Window>().LastOrDefault();
            if (dlg is null) { Console.Error.WriteLine("no dialog for " + name); return; }
            await Capture(dlg, $"{name}-{t}");
            dlg.Close();
            await Pump(100);
        }
    }

    static void Expand(ConnectionTreeItem item)
    {
        if (item.Connection is null) item.IsExpanded = true;
        foreach (var c in item.Children) Expand(c);
    }

    static ConnectionTreeItem? Find(IEnumerable<ConnectionTreeItem> items, string name)
    {
        foreach (var i in items)
        {
            if (i.Name == name) return i;
            var f = Find(i.Children, name);
            if (f is not null) return f;
        }
        return null;
    }

    static (ConvergeDbContextFactory, DatabaseFile) NewDb(bool fresh)
    {
        var file = new DatabaseFile(Path.Combine(Entry.Work, Guid.NewGuid().ToString("N") + ".db"), kdfIterations: 2);
        return (new ConvergeDbContextFactory(file), file);
    }

    static Task CreateAsyncShim(this VaultStore store, string pw) { store.Create(pw); return Task.CompletedTask; }

    static MainWindowViewModel MainVm(ConvergeDbContextFactory f, DatabaseFile file, Vault vault, FakeDialogs dialogs, ISessionFactory sf) => new(
        new ConnectionService(f), new SettingsService(f), new VaultStore(f, vault, file), dialogs,
        new SessionManager(sf), new FakeLinks(), new BackupService(file), new ImportService(f, vault, file),
        new RdmImportService(f, vault), new FakeLogSettings(), new FakeWindows(), new FakeLifetime(), new FakePlaces(), new FakeKeyboard());

    static async Task<Dictionary<string, int>> Seed(ConvergeDbContextFactory f)
    {
        var cs = new ConnectionService(f);
        var ids = new Dictionary<string, int>();
        var prod = await cs.CreateFolderAsync("Production", null);
        var office = await cs.CreateFolderAsync("Office", null);
        var lab = await cs.CreateFolderAsync("Lab", null);
        var pi = await cs.CreateFolderAsync("Pi cluster", lab);
        new SettingsService(f).Set(SettingsService.OpenFolders, $"{prod},{office},{lab},{pi}");
        async Task Add(string name, string host, string proto, int port, string user, int? folder) =>
            ids[name] = await cs.AddConnectionAsync(new Connection { Name = name, Host = host, Protocol = proto, Port = port, Username = user, AuthType = "Password", FolderId = folder });
        await Add("web-01", "10.0.0.21", "SSH", 22, "deploy", prod);
        await Add("web-02", "10.0.0.22", "SSH", 22, "deploy", prod);
        await Add("db-01", "10.0.0.30", "SSH", 22, "admin", prod);
        await Add("File server", "files.example.lan", "RDP", 3389, "EXAMPLE\\admin", prod);
        await Add("Office PC", "office-pc.example.lan", "RDP", 3389, "EXAMPLE\\alex", office);
        await Add("Reception PC", "10.0.1.15", "RDP", 3389, "EXAMPLE\\frontdesk", office);
        await Add("Design Mac", "design-mac.example.lan", "Mac", 5900, "alex", office);
        await Add("Test VM", "10.0.2.50", "VNC", 5900, "", lab);
        await Add("pi-01", "10.0.2.11", "SSH", 22, "pi", pi);
        await Add("pi-02", "10.0.2.12", "SSH", 22, "pi", pi);
        await Add("pi-03", "10.0.2.13", "SSH", 22, "pi", pi);
        await Add("build-box", "10.0.0.40", "VNC", 5900, "", null);
        await Add("nas.example.lan", "nas.example.lan", "SSH", 22, "admin", null);
        return ids;
    }
}

// Stand-ins for the remote content of a session (not part of the audit)
public sealed class DemoTerminalSession(Connection c) : Session(c)
{
    protected override Task OnConnectAsync(CancellationToken ct) => Task.CompletedTask;
    protected override Task OnDisconnectAsync() => Task.CompletedTask;
}

public sealed class DemoDesktopSession(Connection c) : Session(c), IMeasuredStream
{
    public StreamStats Stats { get; } = new("demo", NullLogger.Instance);
    public IReadOnlyList<KeyValuePair<string, string>> StreamFacts() => [];
    protected override Task OnConnectAsync(CancellationToken ct) => Task.CompletedTask;
    protected override Task OnDisconnectAsync() => Task.CompletedTask;
}

public sealed class DemoFailingSession(Connection c) : Session(c)
{
    protected override Task OnConnectAsync(CancellationToken ct) =>
        throw new InvalidOperationException("No route to host (10.0.0.40:5900).");
    protected override Task OnDisconnectAsync() => Task.CompletedTask;
}

public sealed class MeasuredSession(Connection c, StreamStats stats) : Session(c), IMeasuredStream
{
    public StreamStats Stats { get; } = stats;
    public IReadOnlyList<KeyValuePair<string, string>> StreamFacts() =>
        [new("Desktop", "1920 x 1080 at 100%"), new("Colours", "32-bit"), new("Graphics pipeline", "On (H.264)")];
    protected override Task OnConnectAsync(CancellationToken ct) => Task.CompletedTask;
    protected override Task OnDisconnectAsync() => Task.CompletedTask;
}

public sealed class DemoFactory : ISessionFactory
{
    static bool _templates;
    public Session Create(Connection connection)
    {
        if (!_templates)
        {
            _templates = true;
            Application.Current!.DataTemplates.Add(new FuncDataTemplate<DemoTerminalSession>((s, _) => new Border
            {
                Background = new SolidColorBrush(Color.Parse("#0C0C0C")),
                Padding = new Thickness(8),
                Child = new TextBlock
                {
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 14,
                    Foreground = new SolidColorBrush(Color.Parse("#CCCCCC")),
                    Text = "Welcome to Ubuntu 24.04.3 LTS (GNU/Linux 6.8.0-49-generic x86_64)\n\nLast login: Thu Dec 18 09:12:44 2026 from 10.0.0.5\ndeploy@web-01:~$ uptime\n 09:14:02 up 41 days,  3:07,  1 user,  load average: 0.08, 0.11, 0.09\ndeploy@web-01:~$ systemctl status nginx --no-pager | head -3\n* nginx.service - A high performance web server and a reverse proxy server\n     Loaded: loaded (/usr/lib/systemd/system/nginx.service; enabled)\n     Active: active (running) since Fri 2026-11-07 06:07:12 UTC; 1 month 10 days ago\ndeploy@web-01:~$ _",
                },
            }));
            Application.Current!.DataTemplates.Add(new FuncDataTemplate<DemoFailingSession>((s, _) => new Border()));
            Application.Current!.DataTemplates.Add(new FuncDataTemplate<DemoDesktopSession>((s, _) => new Border
            {
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.Parse("#0A3A6B"), 0), new GradientStop(Color.Parse("#1F6FB2"), 1) },
                },
            }));
        }
        return connection.Protocol switch
        {
            "SSH" => new DemoTerminalSession(connection),
            "VNC" when connection.Name == "build-box" => new DemoFailingSession(connection),
            _ => new DemoDesktopSession(connection),
        };
    }
}

public sealed class Clock : TimeProvider
{
    public long Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Ticks;
    public void Advance(TimeSpan by) => Ticks += by.Ticks;
}

sealed class FakePlaces : IWindowPlaces
{
    public WindowPlace? MainWindow => null;
    public void SaveMainWindow(WindowPlace place) { }
}
sealed class FakeKeyboard : IKeyboardSettings
{
    public CommandKey CommandKey => CommandKey.WindowsKey; public void SetCommandKey(CommandKey key) { }
    public bool ShowSystemKeysNotice => false; public void SetShowSystemKeysNotice(bool show) { }
    public event Action<string>? SystemKeysUnavailable { add { } remove { } }
}
sealed class FakeLifetime : IAppLifetime { public void Restart() { } }
sealed class FakeLogSettings : ILogSettings
{
    public LogDetail Level => LogDetail.Info;
    public void SetLevel(LogDetail level) { }
    public int DaysKept => 14;
    public bool SetDaysKept(int days) => false;
    public bool IronRdpLogRunning => false;
    public int DeleteLogs() => 0;
    public Task OpenFolderAsync() => Task.CompletedTask;
}
sealed class FakeWindows : ISessionWindows
{
    public void Open(SessionWindowViewModel window) { }
    public void Close(Session session) { }
    public void Activate(Session session) { }
    public void ShowConnectionInfo(ConnectionInfoViewModel info) { }
}
sealed class FakeLinks : ILinkOpener { public Task OpenAsync(string url) => Task.CompletedTask; }

sealed class SilentMusic : IAboutMusic { public void Start() { } public void Stop() { } }

sealed class FakeDialogs : IDialogService
{
    public string? NewMasterPassword { get; set; }
    public string? LastConfirm, LastMessage, LastMessageTitle, LastPrompt, LastPromptTitle, SaveAnswer;
    public ConfirmButtons? LastConfirmButtons;
    public Task<bool> ConfirmAsync(string message, ConfirmButtons? buttons = null) { LastConfirm = message; LastConfirmButtons = buttons; return Task.FromResult(false); }
    public Task ShowMessageAsync(string message, string title = "Notice") { LastMessage = message; LastMessageTitle = title; return Task.CompletedTask; }
    public Task<bool> ShowNoticeAsync(string title, string message) => Task.FromResult(false);
    public Task<string?> PromptAsync(string title, string prompt, string initialText = "") { LastPromptTitle = title; LastPrompt = prompt; return Task.FromResult<string?>(null); }
    public Task<Connection?> EditConnectionAsync(Connection? connection) => Task.FromResult<Connection?>(null);
    public Task<AppSettings?> EditSettingsAsync(AppSettings current) => Task.FromResult<AppSettings?>(null);
    public Task<string?> CreateMasterPasswordAsync() => Task.FromResult(NewMasterPassword);
    public Task<bool> UnlockVaultAsync() => Task.FromResult(true);
    public Task<bool> ChangeMasterPasswordAsync() => Task.FromResult(true);
    public Task ShowAboutAsync() => Task.CompletedTask;
    public Task<string?> PromptPasswordAsync(string title, string prompt) => Task.FromResult<string?>(null);
    public Task<PasswordReply?> PromptConnectionPasswordAsync(string title, string prompt) => Task.FromResult<PasswordReply?>(null);
    public Task<FolderChoice?> PickTargetFolderAsync(string prompt, IReadOnlyList<FolderChoice> folders) => Task.FromResult<FolderChoice?>(null);
    public Task<string?> PickSaveFileAsync(string title, string suggestedName, string? startFolder, string fileTypeName, string pattern) => Task.FromResult(SaveAnswer);
    public Task<string?> PickOpenFileAsync(string title, string? startFolder, string fileTypeName, string[] patterns) => Task.FromResult<string?>(null);
    public Task<string?> PickFolderAsync(string title, string? startFolder) => Task.FromResult<string?>(null);
}
