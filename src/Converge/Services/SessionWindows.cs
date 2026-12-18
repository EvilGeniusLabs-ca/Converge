using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Converge.Sessions;
using Converge.ViewModels;
using Converge.Views;

namespace Converge.Services
{
    // Opens a real window for each popped-out session. The windows have no owner,
    // so each is its own entry in Alt+Tab and the taskbar and can go to any monitor.
    // A new window opens on the main window's monitor, so full screen fills the
    // screen Converge is on.
    public sealed class SessionWindows : ISessionWindows
    {
        private readonly Dictionary<Session, SessionWindow> _open = new();
        private readonly Func<Window> _main;

        // The main window is looked up when needed: this service exists before it
        public SessionWindows(Func<Window> main) => _main = main;

        public void Open(SessionWindowViewModel window)
        {
            if (_open.ContainsKey(window.Session))
            {
                Activate(window.Session);
                return;
            }

            var view = new SessionWindow { DataContext = window };
            // Where this connection's window was last time, if that screen is still
            // there; otherwise on the main window's screen
            if (!WindowPlacing.TryPlace(view, window.StartPlace))
                PlaceOnMainScreen(view);
            var place = WindowPlacing.Track(view);
            _open[window.Session] = view;
            view.Closed += (_, _) =>
            {
                _open.Remove(window.Session);
                window.WindowClosed(place());
            };
            view.Show();
        }

        // The main window comes forward when the window in front closes (Dock, or
        // leaving full screen back to the tab)
        public void Close(Session session)
        {
            if (!_open.Remove(session, out var view))
                return;
            var wasActive = view.IsActive;
            view.Close();
            if (wasActive)
                _main().Activate();
        }

        private void PlaceOnMainScreen(Window view)
        {
            var main = _main();
            if ((main.Screens.ScreenFromWindow(main) ?? main.Screens.Primary) is not { } screen)
                return;
            var area = screen.WorkingArea;
            var width = Math.Min((int)(view.Width * screen.Scaling), area.Width);
            var height = Math.Min((int)(view.Height * screen.Scaling), area.Height);
            view.WindowStartupLocation = WindowStartupLocation.Manual;
            view.Position = new PixelPoint(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2);
        }

        private readonly Dictionary<Session, ConnectionInfoWindow> _info = new();

        public void ShowConnectionInfo(ConnectionInfoViewModel info)
        {
            if (_info.TryGetValue(info.Session, out var open))
            {
                open.Activate();
                return;
            }

            var view = new ConnectionInfoWindow { DataContext = info };
            PlaceOnMainScreen(view);
            _info[info.Session] = view;
            void SessionDisposed(object? sender, EventArgs e) => Avalonia.Threading.Dispatcher.UIThread.Post(view.Close);
            info.Session.Disposed += SessionDisposed;
            view.Closed += (_, _) =>
            {
                info.Session.Disposed -= SessionDisposed;
                _info.Remove(info.Session);
            };
            view.Show();
        }

        public void Activate(Session session)
        {
            if (!_open.TryGetValue(session, out var view))
                return;
            if (view.WindowState == Avalonia.Controls.WindowState.Minimized)
                view.WindowState = Avalonia.Controls.WindowState.Normal;
            view.Activate();
        }
    }
}
