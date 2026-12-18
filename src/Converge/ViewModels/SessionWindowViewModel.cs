using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Converge.Data;
using Converge.Sessions;

namespace Converge.ViewModels
{
    // A popped-out session's window. Its full screen is its own; everything else
    // (reconnect, disconnect, close, dock) is the main window's command, so status
    // messages and the session list stay in one place.
    public partial class SessionWindowViewModel : ObservableObject, ISessionCommands
    {
        public SessionWindowViewModel(Session session, MainWindowViewModel main)
        {
            Session = session;
            Main = main;
        }

        public Session Session { get; }

        public MainWindowViewModel Main { get; }

        public string WindowTitle => $"{Session.Title} - Converge";

        [ObservableProperty]
        private bool isFullScreen;

        // Opened by full screen from a tab: leaving full screen goes back to the tab
        public bool DockWhenFullScreenEnds { get; init; }

        // Where the window was last time for this connection (appearance.md:
        // Persistence); null places it on the main window's screen
        public WindowPlace? StartPlace => Session.Connection.WindowWidth is int width && Session.Connection.WindowHeight is int height
            ? new WindowPlace(Session.Connection.WindowX ?? 0, Session.Connection.WindowY ?? 0, width, height)
            : null;

        partial void OnIsFullScreenChanged(bool value)
        {
            Main.SessionManager.FullScreenChanged(Session, value);
            // Remembered for the connection: full screen, or back to its window
            if (value)
                Main.RememberView(Session, MainWindowViewModel.FullScreenView);
            else if (!DockWhenFullScreenEnds)
                Main.RememberView(Session, MainWindowViewModel.WindowView);
            if (!value && DockWhenFullScreenEnds && Main.SessionManager.IsPoppedOut(Session))
                Main.DockCommand.Execute(Session);
        }

        public IAsyncRelayCommand<Session> ReconnectCommand => Main.ReconnectCommand;

        [RelayCommand]
        private void ToggleFullScreen() => IsFullScreen = !IsFullScreen;

        // Closing the window closes the session, as the tab's X does
        public void WindowClosed(WindowPlace place)
        {
            // A window that existed only for full screen from a tab is not the
            // connection's window: its place is not remembered
            if (!DockWhenFullScreenEnds)
                Main.RememberWindowPlace(Session, place);
            // Full screen ends with the window - the bar's back-to-tabs button docks
            // without switching it off first
            if (IsFullScreen)
                Main.SessionManager.FullScreenChanged(Session, false);
            if (Main.SessionManager.IsPoppedOut(Session))
                Main.CloseSessionCommand.Execute(Session);
        }
    }
}
