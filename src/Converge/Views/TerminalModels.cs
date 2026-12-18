using System.Runtime.CompilerServices;
using Avalonia.Threading;
using Converge.Sessions;
using SvcSystems.UI.Terminal;

namespace Converge.Views
{
    // The terminal screen behind each SSH session: its buffer, scrollback, and
    // selection. Avalonia rebuilds a tab's content every time the tab is selected,
    // so the screen cannot live in the view; it lives here, one per session, for as
    // long as the session does. Visual plumbing only: bytes from the session go to
    // the screen, keystrokes and size changes go back.
    public static class TerminalModels
    {
        private static readonly ConditionalWeakTable<SshSession, TerminalControlModel> Models = new();

        public static TerminalControlModel For(SshSession session) =>
            Models.GetValue(session, Create);

        private static TerminalControlModel Create(SshSession session)
        {
            var model = new TerminalControlModel(new TerminalOptions
            {
                Cols = 120,
                Rows = 32,
                TermName = SshSession.TerminalType,
                // Reflowing on resize corrupts full-screen programs such as vim and htop
                ReflowOnResize = false,
            });

            session.OutputReceived += bytes => Dispatcher.UIThread.Post(() => model.Feed(bytes, bytes.Length));
            model.UserInput += (_, e) => session.Send(e.Data);
            model.SizeChanged += (_, e) => session.Resize(e.Cols, e.Rows, e.Width, e.Height);
            session.Resize(model.Terminal.Cols, model.Terminal.Rows, 0, 0);
            return model;
        }
    }
}
