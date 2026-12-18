using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Converge.Data;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Converge.Sessions
{
    // The open sessions, in tab order, and the one in front. Opening a connection
    // that is already open switches to it rather than starting a second session
    // (Richard, 2026-09-30; asking "new session or switch?" is for a later version).
    public sealed partial class SessionManager : ObservableObject
    {
        private readonly ISessionFactory _factory;

        // Tab actions are logged at Detailed (Debug in the logger), by session name:
        // switching, closing, reordering, pop out and dock, full screen (2026-10-08)
        private readonly ILogger _log;

        [ObservableProperty]
        private Session? activeSession;

        public SessionManager(ISessionFactory factory, ILogger<SessionManager>? logger = null)
        {
            _factory = factory;
            _log = (ILogger?)logger ?? NullLogger.Instance;
        }

        // The tab last logged as in front: the tab strip drops and restores its
        // selection while a tab moves, which is not a switch
        private Session? _loggedActive;

        partial void OnActiveSessionChanged(Session? value)
        {
            if (value is null || ReferenceEquals(value, _loggedActive))
                return;
            _loggedActive = value;
            _log.LogDebug("{Title}: tab in front", value.Title);
        }

        // A new session is in its tab and about to connect
        public event Action<Session>? Opened;

        // The sessions in tabs, in tab order
        public ObservableCollection<Session> Sessions { get; } = new();

        // Sessions popped out into windows of their own
        public ObservableCollection<Session> PoppedOut { get; } = new();

        // Every open session, tabs first
        public IEnumerable<Session> All => Sessions.Concat(PoppedOut);

        // Whether there are tabs to show
        public bool HasSessions => Sessions.Count > 0;

        public bool IsPoppedOut(Session session) => PoppedOut.Contains(session);

        public Session? FindOpen(int connectionId) =>
            All.FirstOrDefault(s => s.Connection.Id == connectionId);

        // The saved connections were changed (an edit, a rename): every open session
        // takes its connection's new settings, used from its next connect - Reconnect
        // after fixing a wrong username must not send the old one again
        public void Refresh(IEnumerable<Connection> saved)
        {
            var byId = saved.ToDictionary(c => c.Id);
            foreach (var session in All)
                if (byId.TryGetValue(session.Connection.Id, out var connection))
                    session.Connection = connection;
        }

        // Every open session of a connection: SSH can have several
        public IReadOnlyList<Session> FindAllOpen(int connectionId) =>
            All.Where(s => s.Connection.Id == connectionId).ToList();

        // SSH opens a new session every time; RDP and VNC switch to the open one
        // (Decisions.md: SSH opens a new session every time)
        public static bool OpensNewSessionEachTime(Connection connection) =>
            string.Equals(connection.Protocol, "SSH", StringComparison.OrdinalIgnoreCase);

        // Switches to the connection's session if it is open - reconnecting it if it
        // had ended - or opens and connects a new one. A popped-out session stays in
        // its window; bringing the window forward is the caller's part. SSH always
        // opens a new one.
        public async Task<Session> OpenAsync(Connection connection)
        {
            if (!OpensNewSessionEachTime(connection) && FindOpen(connection.Id) is Session open)
            {
                if (!IsPoppedOut(open))
                    ActiveSession = open;
                if (open.CanReconnect)
                    await open.ConnectAsync();
                return open;
            }

            var session = _factory.Create(connection);
            // The password first, so cancelling never makes a tab (2026-11-05)
            if (!await session.AskPasswordFirstAsync())
            {
                await session.DisposeAsync();
                return session;
            }
            session.Title = FreeTitle(connection);
            session.ExitedCleanly += async (_, _) => await CloseAsync(session);
            // Cancelling the password prompt means "do not connect": no tab is left
            // behind with "Could not connect" (2026-11-05)
            session.PromptCancelled += async (_, _) => await CloseAsync(session);
            Sessions.Add(session);
            OnPropertyChanged(nameof(HasSessions));
            ActiveSession = session;
            // Before connecting, so the session can be put back the way it was last
            // shown (a window, full screen) without first appearing in a tab
            Opened?.Invoke(session);
            await session.ConnectAsync();
            return session;
        }

        // Disconnects and removes it. The neighbouring tab comes to the front.
        public async Task CloseAsync(Session session)
        {
            if (IsPoppedOut(session))
            {
                await session.DisposeAsync();
                PoppedOut.Remove(session);
                _log.LogDebug("{Title}: window closed", session.Title);
                return;
            }

            if (!Sessions.Contains(session))
                return;

            await session.DisposeAsync();
            RemoveTab(session);
            _log.LogDebug("{Title}: tab closed", session.Title);
        }

        // Takes the session out of the tabs into a window of its own (the window is
        // the caller's part). The session keeps running.
        public void PopOut(Session session)
        {
            if (!Sessions.Contains(session))
                return;

            RemoveTab(session);
            PoppedOut.Add(session);
            _log.LogDebug("{Title}: popped out into its own window", session.Title);
        }

        // Puts a popped-out session back in a tab, at the end, in front. The session
        // keeps running.
        public void Dock(Session session)
        {
            if (!PoppedOut.Remove(session))
                return;

            Sessions.Add(session);
            OnPropertyChanged(nameof(HasSessions));
            _log.LogDebug("{Title}: docked back into a tab", session.Title);
            ActiveSession = session;
        }

        // Full screen belongs to the session's window; it reports here so every
        // tab action is logged in one place
        public void FullScreenChanged(Session session, bool on) =>
            _log.LogDebug("{Title}: full screen {State}", session.Title, on ? "on" : "off");

        // "web", then "web (2)", "web (3)": the lowest number no open session of
        // the connection has
        private string FreeTitle(Connection connection)
        {
            var taken = FindAllOpen(connection.Id).Select(s => s.Title).ToHashSet();
            for (var n = 1; ; n++)
            {
                var title = n == 1 ? connection.Name : $"{connection.Name} ({n})";
                if (!taken.Contains(title))
                    return title;
            }
        }

        private void RemoveTab(Session session)
        {
            var index = Sessions.IndexOf(session);
            Sessions.RemoveAt(index);
            OnPropertyChanged(nameof(HasSessions));
            if (ReferenceEquals(ActiveSession, session) || ActiveSession is null)
                ActiveSession = Sessions.Count == 0 ? null : Sessions[Math.Min(index, Sessions.Count - 1)];
        }

        // Moves a tab to a new place in the order (dragging a tab). The tab in front
        // stays in front: the tab strip may drop its selection while the item moves.
        public void Move(Session session, int index)
        {
            var from = Sessions.IndexOf(session);
            if (from < 0)
                return;

            index = Math.Clamp(index, 0, Sessions.Count - 1);
            if (from == index)
                return;

            var active = ActiveSession;
            Sessions.Move(from, index);
            ActiveSession = active;
            _log.LogDebug("{Title}: tab moved from place {From} to {To}", session.Title, from + 1, index + 1);
        }

        public async Task CloseAllAsync()
        {
            foreach (var session in All.ToList())
                await CloseAsync(session);
        }
    }
}
