---
type: article
title: "Work in a session"
slug: "work-in-a-session"
book_slug: "converge-help"
chapter_slug: "sessions"
position: 0
draft: false
---

This page helps you use an open session: type in a terminal, work on a remote desktop, and send the keys your own computer keeps for itself.

## Use an SSH terminal

An SSH session shows a terminal connected to the server. It is the same size as its tab and follows it when the tab changes size.

- **Copy**: select text, then press Ctrl+Shift+C, or Ctrl+C (Cmd+C on a Mac). With nothing selected, Ctrl+C goes to the server as usual, to stop the running command.
- **Paste**: press Ctrl+V, Ctrl+Shift+V or Shift+Insert (Cmd+V on a Mac).
- **Right-click**: copies the selected text, or pastes when nothing is selected, as PuTTY and Windows Terminal do.
- **Bigger or smaller text**: press Ctrl+plus or Ctrl+minus (Cmd on a Mac). Converge remembers the size for that connection.

Because Ctrl+V pastes, the server never receives Ctrl+V itself.

The session menu (see "Arrange tabs and windows") also has **Select All**, **Clear Scrollback**, **Larger Text** and **Smaller Text**. **Clear Scrollback** forgets the lines that have scrolled off the top; the screen stays as it is.

Typing `exit`, or signing out any other way, closes the tab.

## Use a remote desktop

An RDP, VNC or Mac session shows the remote desktop in its tab. Converge asks the remote computer for a desktop the size of the tab, so text is sharp. When the tab changes size, the remote desktop changes with it, if the remote computer can.

The mouse and keyboard go to the remote desktop while the session has the keyboard. To give the keyboard back to Converge, select the connection list or anything outside the session.

## Send keys your computer keeps for itself

Some key combinations normally act on your own computer, not the program in front: switching windows with Alt+Tab, for example. While a remote desktop has the keyboard and Converge is the window in front, Converge sends these keys to the remote desktop instead, as Windows' own Remote Desktop client does.

On Windows, Alt+Tab, Alt+F4, the Windows key, Ctrl+Esc and Print Screen go to the remote desktop. The right Alt key stays with your computer, because many keyboards use it to type accented letters.

On a Mac, keys such as Cmd+Tab, Cmd+Space, Cmd+Q and the screenshot keys go to the remote desktop. Converge needs permission for this (see the next section).

On Linux, keys such as Super, Alt+Tab, Alt+F4, Ctrl+Esc and Print Screen go to the remote desktop. This works on X11 desktops. On a Wayland desktop, the desktop itself decides whether Converge may take the keys: KDE has a setting for it, and GNOME keeps a list of allowed programs. If the desktop refuses, those keys keep acting on your computer and Converge cannot tell.

No program can take Ctrl+Alt+Del or Windows+L from Windows. To send those, use **Send Keys**:

1. Right-click the session's tab and select **Send Keys**, or in full screen select the keyboard button on the bar at the top.
2. Choose the keys: **Ctrl+Alt+Del**, **Ctrl+Shift+Esc (Task Manager)**, **Windows+L (Lock)**, **Windows**, **Alt+Tab**, **Alt+F4**, **Ctrl+Esc** or **Print Screen**.

The status bar says which keys were sent.

### Allow Converge to take the keys on a Mac

macOS asks you to allow Converge under Accessibility the first time it needs to. If you do not, Converge shows a notice once each time it runs.

![The notice on a Mac when Converge cannot take the keys.](../markdown/assets/system-keys-notice.png)

*The notice on a Mac when Converge cannot take the keys.*

1. Open **System Settings** > **Privacy & Security** > **Accessibility**.
2. Switch on **Converge**.

Until you do, those keys act on your Mac, and **Send Keys** still sends them.

macOS forgets the permission each time you install a new version of Converge. Switch it on again after each update.

To stop the notice, select **Don't show this again**. This also stops macOS asking. To have it back, go to **Edit** > **Settings...** and select **Tell me when keys such as Alt+Tab cannot be sent to the remote desktop**.

On Linux, the same notice appears when another program is holding the keyboard. Converge keeps trying, and the keys reach the remote desktop once that program lets go.

### Choose what Cmd does on a Mac

On a Mac, you choose what the Cmd key becomes on a Windows or Linux desktop:

1. Go to **Edit** > **Settings...**
2. Under **Keyboard**, in **Cmd key on a Windows or Linux desktop**, choose:
   - **Windows key**: the key in the same place on a PC keyboard. This is the default.
   - **Ctrl**: Cmd+C copies and Cmd+V pastes on the remote desktop, as in Microsoft's Remote Desktop app for Mac.
3. Select **Save**.

A remote Mac always gets Cmd as Cmd.

## Older Windows computers

Windows 7, Windows Server 2008 R2 and older Linux Remote Desktop servers cannot change the size of their desktop once connected. Converge notices this by itself the first time you connect, reconnects once at the right size, and remembers it for that connection.

When the tab changes size later, the picture is stretched to fit, and a bar at the top asks: "This desktop cannot change size, so it is stretched to fit the tab. Reconnect to fit the new size? Open windows are kept."

- Select **Reconnect** for a sharper picture. It takes a few seconds.
- Select **Not now** to keep the stretched picture. Converge asks again only if the size changes again.

Windows 7 needs its updates before Converge, or any current Remote Desktop program, can connect to it. Without them, the connection fails with an error about authentication or decryption. The Legacy Update tool (legacyupdate.net) brings an old Windows 7 up to date.

## VNC desktops and encryption

Some VNC servers, such as TigerVNC, can change the size of their desktop to fit the tab. Others share a real screen at a fixed size, which Converge stretches to fill the tab, keeping its shape.

A VNC session is encrypted when the server offers encryption with a certificate. Converge checks the certificate the same way as for RDP (see "Check that it is the computer you expect").

If the server offers no encryption, the session still connects, but what you type and see can be read by anyone on the network. The tab shows an open lock, and a notice over the desktop says "This session is not encrypted." Select **OK** to hide the notice until the next time you connect.

Important: use a session that is not encrypted only on a network you trust, such as your own home network.

With no **Username** on the connection, Converge signs in with the VNC password. With a **Username**, it signs in with that account's password, if the server allows it.

## Mac desktops

Converge reaches a Mac through Screen Sharing, which must be switched on in the Mac's **System Settings** > **General** > **Sharing**.

- With a **Username** on the connection, Converge signs in with that Mac account. The account must be allowed under Screen Sharing's "Allow access for". Use the account's short name, the one in its home folder's name, not the full name.
- With no **Username**, Converge uses the VNC password. On the Mac, Screen Sharing's "VNC viewers may control screen with password" must be on.

Your password is sent protected, but the session itself is not encrypted, so the tab shows the open lock.
