using Converge.Sessions;
using Converge.ViewModels;

namespace Converge.Services
{
    // Windows of their own for popped-out sessions. The app opens real windows
    // (SessionWindows); tests record what was opened and closed.
    public interface ISessionWindows
    {
        void Open(SessionWindowViewModel window);

        // Closes the session's window without touching the session
        void Close(Session session);

        // Brings the session's window to the front
        void Activate(Session session);

        // The session's connection information window: opened, or brought forward
        // if it is open already. It closes with the session.
        void ShowConnectionInfo(ConnectionInfoViewModel info);
    }
}
