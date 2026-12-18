using Avalonia.Controls;
using Avalonia.Input;
using Converge.Sessions;
using Converge.ViewModels;

namespace Converge.Views;

// The one right-click menu for a session (Decisions.md: Session menus), opened from
// the tab label, a popped-out window's strip, or anywhere on its full-screen bar. Built
// when it opens, so what shows (Reconnect when it applies, Pop Out or Dock) fits the
// session and the window at that moment. Every item is a command on the view
// models, except the terminal's own Select All and Clear Scrollback.
internal static class SessionMenu
{
    // window is the popped-out window holding the session; null for the main window
    public static void Open(Control target, Session session, MainWindowViewModel main, SessionWindowViewModel? window)
    {
        var menu = new ContextMenu();
        var items = menu.Items;

        var fullScreen = window?.IsFullScreen == true;
        items.Add(new MenuItem
        {
            Header = fullScreen ? "Exit Full Screen" : "Full Screen",
            InputGesture = new KeyGesture(Key.F11),
            Command = window is null ? main.ToggleFullScreenCommand : window.ToggleFullScreenCommand,
            CommandParameter = session,
        });
        items.Add(window is null
            ? Item("Pop Out", "Move this session into a window of its own. Dock in that window brings it back to a tab.",
                main.PopOutCommand, session)
            : Item("Dock", "Put this session back in a tab in Converge's main window.", main.DockCommand, session));
        items.Add(Item("Edit Connection...", "Change this connection's settings. Display settings reach this session at once; some ask to reconnect.",
            main.EditSessionConnectionCommand, session));
        if (session is IMeasuredStream)
            items.Add(Item("Connection Information...", "How the remote picture is streaming: data received, frames drawn, processor use, and the settings in effect.",
                main.ShowConnectionInfoCommand, session));

        if (session is ISendsKeys)
        {
            items.Add(new Separator());
            var sendKeys = new MenuItem { Header = "Send Keys" };
            ToolTip.SetTip(sendKeys, "Send a key combination the local system keeps for itself, or that is easier from a menu.");
            AddKeys(sendKeys.Items, session, main);
            items.Add(sendKeys);
        }

        if (session is IRemoteFiles { CopiedFiles: { } copied })
        {
            items.Add(new Separator());
            var count = copied.Files.Count(f => !f.IsFolder);
            items.Add(Item("Save Copied Files...",
                $"Save the {count} {(count == 1 ? "file" : "files")} copied on the remote desktop into a folder you choose.",
                main.SaveCopiedFilesCommand, session));
        }

        if (session is SshSession ssh)
        {
            items.Add(new Separator());
            var selectAll = new MenuItem { Header = "Select All" };
            ToolTip.SetTip(selectAll, "Select everything in the terminal, scrollback included. Right-click copies it.");
            selectAll.Click += (_, _) => TerminalModels.For(ssh).SelectAll();
            items.Add(selectAll);
            var clear = new MenuItem { Header = "Clear Scrollback" };
            ToolTip.SetTip(clear, "Forget the lines scrolled off the top. The screen stays as it is.");
            // Erase Saved Lines (ED 3), as xterm and Windows Terminal clear it
            clear.Click += (_, _) => TerminalModels.For(ssh).Feed("\u001b[3J");
            items.Add(clear);
            // Text size, as Ctrl+plus and Ctrl+minus; remembered for the connection
            var larger = new MenuItem { Header = "Larger Text", InputGesture = new KeyGesture(Key.OemPlus, KeyModifiers.Control) };
            ToolTip.SetTip(larger, "Make the terminal's text bigger. Remembered for this connection.");
            larger.Click += async (_, _) => await ssh.ChangeFontSizeAsync(1);
            items.Add(larger);
            var smaller = new MenuItem { Header = "Smaller Text", InputGesture = new KeyGesture(Key.OemMinus, KeyModifiers.Control) };
            ToolTip.SetTip(smaller, "Make the terminal's text smaller. Remembered for this connection.");
            smaller.Click += async (_, _) => await ssh.ChangeFontSizeAsync(-1);
            items.Add(smaller);
        }

        items.Add(new Separator());
        if (session.CanReconnect)
            items.Add(Item("Reconnect", "Connect this session again.", main.ReconnectCommand, session));
        items.Add(Item("Disconnect", window is null ? "Disconnect and close this tab." : "Disconnect and close this window.",
            main.CloseSessionCommand, session));

        menu.Open(target);
    }

    // Send Keys on its own, from the keyboard button on the full-screen bar
    public static void OpenSendKeys(Control target, Session session, MainWindowViewModel main)
    {
        var menu = new ContextMenu();
        AddKeys(menu.Items, session, main);
        menu.Open(target);
    }

    private static void AddKeys(ItemCollection items, Session session, MainWindowViewModel main)
    {
        foreach (var group in KeyCombinations.MenuGroups)
        {
            if (items.Count > 0)
                items.Add(new Separator());
            foreach (var keys in group)
            {
                var item = new MenuItem { Header = KeyCombinations.Label(keys) };
                item.Click += (_, _) => main.SendKeys(session, keys);
                items.Add(item);
            }
        }
    }

    private static MenuItem Item(string header, string tip, System.Windows.Input.ICommand command, Session session)
    {
        var item = new MenuItem { Header = header, Command = command, CommandParameter = session };
        ToolTip.SetTip(item, tip);
        return item;
    }
}
