---
type: article
title: "Reference"
slug: "reference"
book_slug: "converge-help"
chapter_slug: "reference"
position: 0
draft: false
---

Keyboard shortcuts, menus and the words this manual uses, in one place.

## Keyboard shortcuts

These work while the connection list side of the window has the keyboard. Inside a session, keys go to the remote computer, except F11.

| Action | Windows and Linux | Mac |
|---|---|---|
| New connection | Ctrl+N or Insert | Cmd+N |
| New folder | Ctrl+Shift+N | Cmd+Shift+N |
| Rename the selected connection or folder | F2 | F2 |
| Delete the selected connection or folder | Delete | Cmd+Backspace |
| Settings | Ctrl+comma | Cmd+comma |
| Open this manual | F1 | F1 |
| Full screen for the session in front, and back | F11 | F11 |

In an SSH terminal:

| Action | Windows and Linux | Mac |
|---|---|---|
| Copy the selected text | Ctrl+Shift+C, or Ctrl+C with text selected | Cmd+C |
| Paste | Ctrl+V, Ctrl+Shift+V or Shift+Insert | Cmd+V |
| Larger text | Ctrl+plus | Cmd+plus |
| Smaller text | Ctrl+minus | Cmd+minus |

## Menus

| Menu | Entries |
|---|---|
| **File** | **New Connection**, **Edit Connection**, **Rename**, **Duplicate Connection**, **Delete Connection**, **Connect**, **Disconnect**, **Create Folder**, **Delete Folder**, **Back Up...**, **Import...**, **Import from Remote Desktop Manager...**, **Change Password**, **Close** |
| **Edit** | **Cut**, **Copy**, **Paste**, **Settings...** |
| **Help** | **About Converge**, **Help**, **Open Log Folder** |

## Connection settings

| Setting | Protocols | What it does |
|---|---|---|
| **Protocol** | All | SSH, RDP, VNC or Mac. |
| **Connection Name** | All | The name in the list. |
| **Host or IP** | All | The computer's network name or address. |
| **Port** | All | Filled in for the protocol: 22, 3389 or 5900. |
| **Username** | All | The account to sign in with. |
| **Authentication Type (SSH only)** | SSH | **Password** or **Key File**. |
| **Password** | All | Leave empty to be asked each time. |
| **Private Key File**, **Passphrase (if any)** | SSH | The key file and its passphrase. |
| **Share the clipboard with the remote desktop** | RDP, VNC, Mac | Copy on one side, paste on the other. On by default. |
| **Font**, **Font size** | SSH | The terminal's text. |
| **Desktop size**, **Scaling** | RDP, VNC | The remote desktop's size, and how big its text looks. |
| **Colours** | RDP, VNC, Mac | Fewer colours send less data. |
| **Picture quality** | VNC, Mac | Lower quality sends less data. |
| **Graphics pipeline** | RDP | **Auto**, **On** or **Off**. |
| **Notes** | All | Anything you want to remember. |

## Words used in this manual

- **Certificate**: what an RDP or VNC server shows to prove which computer it is. It says who made it and when it runs out.
- **Connection**: a computer you have saved in Converge, with its address, how to sign in, and how it should look.
- **Folder**: a group of connections in the list. Folders can be inside other folders.
- **Graphics pipeline**: a newer way for Windows to send its screen to Converge, as compressed video (H.264).
- **Host key**: the long code that identifies an SSH server.
- **Key file**: a file that proves who you are to an SSH server, used instead of a password.
- **Log**: a text file a day in which Converge writes what it did.
- **Master password**: the password you choose the first time you start Converge. It unlocks everything Converge saves. It cannot be recovered.
- **RDP** (Remote Desktop Protocol): the way to reach a Windows desktop.
- **Session**: one open use of a connection, shown in a tab or a window of its own.
- **Session menu**: the menu you get by right-clicking a session's tab, its window's top strip, or the full-screen bar.
- **SSH** (Secure Shell): the way to reach a terminal on another computer.
- **Terminal**: a window where you type commands and see what they print.
- **VNC** (Virtual Network Computing): the way to reach a Linux desktop, a Mac, or another VNC server.
