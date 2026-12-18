using CommunityToolkit.Mvvm.ComponentModel;
using Converge.Data;
using Converge.Data.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Converge.Sessions
{
    public enum SessionState
    {
        // Created, not yet asked to connect
        New,
        Connecting,
        Connected,
        // Ended by the user, or by the server; the tab stays so it can reconnect
        Disconnected,
        // Could not connect, or dropped with an error (see Error)
        Failed
    }

    // A password prompt a protocol needs shown before it connects
    public sealed record PasswordPrompt(ISessionPrompts Prompts, string Title, string Text);

    // One open session of a saved connection: what every protocol gives the window
    // it is shown in. A session is a plain object - no Avalonia - and the app picks
    // a view for each kind of session. Protocols implement OnConnectAsync and
    // OnDisconnectAsync; the base class keeps the state and the error right.
    public abstract partial class Session : ObservableObject, IAsyncDisposable
    {
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsConnected))]
        [NotifyPropertyChangedFor(nameof(IsBusy))]
        [NotifyPropertyChangedFor(nameof(CanReconnect))]
        [NotifyPropertyChangedFor(nameof(IsFailed))]
        [NotifyPropertyChangedFor(nameof(StatusText))]
        private SessionState state = SessionState.New;

        // What went wrong, for Failed; empty otherwise
        [ObservableProperty]
        private string error = string.Empty;

        // Connected without encryption - a VNC server offering only the plain VNC
        // password. The tab shows an open lock (Decisions.md: VNC encryption).
        [ObservableProperty]
        private bool notEncrypted;

        protected Session(Connection connection, ILogger? logger = null)
        {
            _connection = connection;
            // The connection's own settings from the start (the field, not the
            // property: nothing is listening yet, and the protocol is not built)
            appearance = AppearanceService.For(connection, H264Support.DecoderAvailable);
            Title = connection.Name;
            Log = logger ?? NullLogger.Instance;
        }

        // At Info a session is named and nothing more (Richard, 2026-10-01); where it
        // goes - host, port, user - is logged from Detailed (Debug in the logger) up.
        protected ILogger Log { get; }

        public Guid Id { get; } = Guid.NewGuid();

        // The saved connection this session was opened from, as last saved: an edit
        // replaces it (SessionManager.Refresh), so the next connect uses the new
        // settings, and its appearance applies at once
        public Connection Connection
        {
            get => _connection;
            internal set
            {
                _connection = value;
                RefreshAppearance();
            }
        }
        private Connection _connection;

        // What applies to this session's look and quality (appearance.md): the
        // connection's own settings, else Converge's defaults. Changes while the
        // session is open - an edit, Ctrl+plus in the terminal - and the view and
        // the protocol follow at once.
        [ObservableProperty]
        private Appearance appearance = AppearanceService.BuiltIn;

        // Saves the appearance overrides the session changed itself, such as the
        // terminal font size (set by SessionFactory)
        public Func<Connection, Task>? SaveAppearance { get; init; }

        partial void OnAppearanceChanged(Appearance? oldValue, Appearance newValue) =>
            AppearanceUpdated(oldValue ?? AppearanceService.BuiltIn, newValue);

        // For protocols: the appearance changed while the session is open - apply
        // what can be applied at once, or ask to reconnect (appearance.md: Applied at
        // once). Called on the thread that changed it (the UI thread in the app).
        protected virtual void AppearanceUpdated(Appearance old, Appearance now)
        {
        }

        // A change that only a new connection can apply: the view offers to
        // reconnect (appearance.md: Applied at once)
        [ObservableProperty]
        private bool reconnectToApply;

        [CommunityToolkit.Mvvm.Input.RelayCommand]
        private void ApplyByReconnecting()
        {
            ReconnectToApply = false;
            Log.LogInformation("{Name}: reconnecting to apply new settings", Connection.Name);
            Reopen();
        }

        [CommunityToolkit.Mvvm.Input.RelayCommand]
        private void ApplyLater() => ReconnectToApply = false;

        protected void RefreshAppearance() =>
            Appearance = AppearanceService.For(_connection, H264Support.DecoderAvailable);

        // A setting the session changed itself (not through the editor): applied at
        // once and remembered for the connection
        protected async Task ChangeAppearanceAsync(Action<Connection> change)
        {
            change(_connection);
            RefreshAppearance();
            if (SaveAppearance is { } save)
            {
                try
                {
                    await save(_connection);
                }
                catch (Exception ex)
                {
                    Log.LogWarning(ex, "{Name}: could not save the appearance setting", _connection.Name);
                }
            }
        }

        // The connection's name; a second SSH session of the same connection gets
        // "name (2)" and so on (SessionManager)
        public string Title { get; internal set; }

        public bool IsConnected => State == SessionState.Connected;
        public bool IsBusy => State == SessionState.Connecting;
        public bool CanReconnect => State is SessionState.Disconnected or SessionState.Failed;
        public bool IsFailed => State == SessionState.Failed;

        // In words, for the window showing the session
        public string StatusText => State switch
        {
            SessionState.New or SessionState.Connecting => "Connecting...",
            SessionState.Connected => "Connected",
            SessionState.Disconnected => "Disconnected",
            _ => "Could not connect"
        };

        // Raised when the remote end finished normally - the user typed exit or
        // logged out - so the session's tab can close itself (Richard, 2026-09-30).
        public event EventHandler? ExitedCleanly;

        // Protocols report endings from their own threads; state changes are moved
        // to the thread that connected (the UI thread in the app) so bindings see
        // them there.
        private SynchronizationContext? _context;

        // Saves a password the user asked to remember (set by SessionFactory: it
        // encrypts and stores it). Null in tests and for sessions made by hand.
        public Func<Connection, string, Task>? SavePassword { get; init; }

        // The password typed at the prompt this connect, when "Remember" was ticked
        private string? _remember;

        // Cancels the connect in progress when the user disconnects before it is
        // done (2026-10-08): the tab is gone at once, and a connect that still
        // succeeds afterwards is closed rather than left running with no tab
        private CancellationTokenSource? _connecting;

        // For protocols: asks for the password when none is saved. Null means the
        // user cancelled. A password to remember is saved only if the connect
        // succeeds, so a mistyped one is never stored.
        protected async Task<string?> AskPasswordAsync(ISessionPrompts prompts, string title, string prompt)
        {
            // Already answered before the tab was made: used once, for this connect
            if (_askedFirst is { } first)
            {
                _askedFirst = null;
                _remember = first.Remember ? first.Password : null;
                return first.Password;
            }

            var reply = await prompts.AskPasswordAsync(title, prompt).ConfigureAwait(false);
            _remember = reply is { Remember: true } ? reply.Password : null;
            _promptCancelled = reply is null;
            return reply?.Password;
        }

        // The user cancelled the password prompt this connect. Whatever the protocol
        // then throws - its own exception, or one wrapped by its library - the
        // connect ends as cancelled, not failed (2026-11-05).
        private bool _promptCancelled;

        // The last connect ended because the user cancelled the password prompt;
        // its tab or window closes (SessionManager)
        public bool Cancelled { get; private set; }

        public event EventHandler? PromptCancelled;

        // The password asked for before the session's tab was made
        private PasswordReply? _askedFirst;

        // For protocols that know before connecting that they will need a password
        // (none saved): the prompt to show. Null when nothing needs asking first.
        protected virtual PasswordPrompt? PasswordNeededFirst() => null;

        // Asks for the password before the session gets a tab, so cancelling never
        // opens one - a tab made and then closed flashes the screen (2026-11-05).
        // False when the user cancelled: the session is not to be opened. Runs on
        // the caller's thread (the UI thread), which then adds the tab.
        public async Task<bool> AskPasswordFirstAsync()
        {
            if (PasswordNeededFirst() is not { } prompt)
                return true;

            var reply = await prompt.Prompts.AskPasswordAsync(prompt.Title, prompt.Text);
            if (reply is null)
            {
                Cancelled = true;
                Log.LogInformation("{Name}: password prompt cancelled; not connecting", Connection.Name);
                return false;
            }
            _askedFirst = reply;
            return true;
        }

        public async Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            if (State is SessionState.Connecting or SessionState.Connected)
                return;

            _context = SynchronizationContext.Current;
            _remember = null;
            _promptCancelled = false;
            Cancelled = false;
            ReconnectToApply = false;

            Error = string.Empty;
            State = SessionState.Connecting;
            Log.LogInformation("Connecting to {Name}", Connection.Name);
            Log.LogDebug("{Name}: {Protocol} to {User}@{Host}:{Port}", Connection.Name, Connection.Protocol, Connection.Username, Connection.Host, Connection.Port);
            using var connecting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _connecting = connecting;
            try
            {
                await OnConnectAsync(connecting.Token);
                if (StoppedByUser(connecting, cancellationToken))
                {
                    // Connected after the user had already disconnected: close it
                    Log.LogInformation("{Name}: connected after it was disconnected; closing", Connection.Name);
                    try
                    {
                        await OnDisconnectAsync();
                    }
                    catch (Exception ex)
                    {
                        Log.LogDebug(ex, "{Name}: closing the late connection failed", Connection.Name);
                    }
                    return;
                }
                State = SessionState.Connected;
                Log.LogInformation("Connected to {Name}", Connection.Name);
                if (_remember is { } password && SavePassword is { } save)
                {
                    _remember = null;
                    try
                    {
                        await save(Connection, password);
                        Log.LogInformation("{Name}: password saved", Connection.Name);
                    }
                    catch (Exception ex)
                    {
                        Log.LogWarning(ex, "{Name}: could not save the password", Connection.Name);
                    }
                }
            }
            catch (Exception ex) when (StoppedByUser(connecting, cancellationToken))
            {
                // The user disconnected while connecting: not a failure
                Log.LogDebug(ex, "{Name}: connect stopped by disconnecting", Connection.Name);
            }
            catch (Exception ex) when (_promptCancelled)
            {
                Cancelled = true;
                State = SessionState.Disconnected;
                Log.LogInformation("{Name}: password prompt cancelled; not connecting", Connection.Name);
                Log.LogDebug(ex, "{Name}: connect ended after the prompt was cancelled", Connection.Name);
                PromptCancelled?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                State = SessionState.Failed;
                Log.LogWarning("Could not connect to {Name}: {Error}", Connection.Name, ex.Message);
                Log.LogDebug(ex, "{Name}: connect failed", Connection.Name);
            }
            finally
            {
                if (ReferenceEquals(_connecting, connecting))
                    _connecting = null;
            }
        }

        // Cancelled by DisconnectAsync, not by the caller's own token
        private static bool StoppedByUser(CancellationTokenSource connecting, CancellationToken caller) =>
            connecting.IsCancellationRequested && !caller.IsCancellationRequested;

        public async Task DisconnectAsync()
        {
            if (State is not (SessionState.Connecting or SessionState.Connected))
                return;

            // Still connecting: stop it (ConnectAsync leaves the state to this)
            if (State == SessionState.Connecting)
            {
                Log.LogInformation("Stopped connecting to {Name}", Connection.Name);
                _connecting?.Cancel();
            }

            try
            {
                await OnDisconnectAsync();
            }
            finally
            {
                State = SessionState.Disconnected;
                Log.LogInformation("Disconnected from {Name}", Connection.Name);
            }
        }

        // For protocols: the connection ended without the user asking (the server
        // closed it, the network dropped). An error marks it Failed.
        protected void Ended(string? error = null) => OnContext(() =>
        {
            if (State is not (SessionState.Connecting or SessionState.Connected))
                return;
            Error = error ?? string.Empty;
            State = error is null ? SessionState.Disconnected : SessionState.Failed;
            if (error is null)
                Log.LogInformation("{Name} was closed by the server", Connection.Name);
            else
                Log.LogWarning("{Name} dropped: {Error}", Connection.Name, error);
        });

        // For protocols: the remote end finished normally. Marks the session
        // disconnected and asks for its tab to be closed.
        protected void Exited() => OnContext(() =>
        {
            if (State is not SessionState.Connected)
                return;
            State = SessionState.Disconnected;
            Log.LogInformation("{Name} ended at the remote end", Connection.Name);
            ExitedCleanly?.Invoke(this, EventArgs.Empty);
        });

        // For protocols: close and open again, as the Reconnect button does - an RDP
        // session that learned its server cannot resize reopens at a size it can show
        protected void Reopen() => OnContext(async () =>
        {
            await DisconnectAsync();
            await ConnectAsync();
        });

        // For protocols: runs on the thread that connected (the UI thread in the
        // app) - for property changes made from the protocol's own threads, which
        // bindings and commands must see there
        protected void OnContext(Action action)
        {
            if (_context is null || SynchronizationContext.Current == _context)
                action();
            else
                _context.Post(_ => action(), null);
        }

        // For views, for the log only: the display scale and the size the remote
        // picture is drawn at, logged when either changes (moving the window to a
        // monitor with different scaling, a new desktop size)
        private (int Width, int Height, double Scale) _shown;

        public void ReportShown(int width, int height, double scale)
        {
            if (_shown == (width, height, scale))
                return;
            if (scale != _shown.Scale)
                Log.LogDebug("{Name}: display scale {Scale}%", Connection.Name, Math.Round(scale * 100));
            _shown = (width, height, scale);
            Log.LogDebug("{Name}: picture {Width}x{Height} drawn at {ShownWidth}x{ShownHeight}",
                Connection.Name, width, height, Math.Round(width / scale), Math.Round(height / scale));
        }

        protected abstract Task OnConnectAsync(CancellationToken cancellationToken);

        protected abstract Task OnDisconnectAsync();

        // Its picture is measured (IMeasuredStream): the tab shows the connection
        // information gauge
        public bool IsMeasured => this is IMeasuredStream;

        // It takes key combinations (ISendsKeys): the full-screen bar shows the
        // keyboard button for Send Keys
        public bool SendsKeys => this is ISendsKeys;

        // The session was closed for good (its tab or window is gone); windows that
        // belong to it close too
        public event EventHandler? Disposed;

        public virtual async ValueTask DisposeAsync()
        {
            await DisconnectAsync();
            Disposed?.Invoke(this, EventArgs.Empty);
            GC.SuppressFinalize(this);
        }
    }
}
