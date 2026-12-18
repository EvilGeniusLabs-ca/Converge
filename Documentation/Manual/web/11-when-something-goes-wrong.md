---
type: article
title: "When something goes wrong"
slug: "when-something-goes-wrong"
book_slug: "converge-help"
chapter_slug: "your-data-and-settings"
position: 2
draft: false
---

This page helps you find out why a connection fails, and tells you where Converge keeps your data.

## A connection fails

- **The message mentions a certificate or a key**: the computer is not the one Converge saw before, or Converge has not seen it yet. See "Check that it is the computer you expect".
- **Windows 7 or Windows Server 2008 R2 refuses with an authentication or decryption error**: it needs its updates. See "Older Windows computers".
- **The picture draws wrongly, or an RDP session keeps dropping**: set **Graphics pipeline** to **Off** for that connection. See "Change how a session looks".
- **One computer drops the connection within a second, while others work**: check that computer for security software that filters its network traffic. Norton has done this. Windows' own Remote Desktop client usually fails the same way when this is the cause.
- **No route to host, or the connection times out**: check the **Host or IP** and **Port** on the connection, and that the computer is switched on and reachable from your network.

For anything else:

1. Go to **Edit** > **Settings...** and set **Log level** to **Detailed**.
2. Try the connection again.
3. Go to **Help** > **Open Log Folder** and open today's log. It says what happened, step by step.

Set the log level back to **Info** afterwards.

## Keys do not reach the remote desktop

- **On a Mac**: Converge needs Accessibility permission. See "Allow Converge to take the keys on a Mac". Remember that macOS forgets it after each update.
- **On Linux with Wayland**: your desktop may not allow Converge to take the keys. Look in your desktop's settings for keyboard shortcuts being taken by programs.
- **Ctrl+Alt+Del and Windows+L**: no program can take these. Use **Send Keys**.

## Where your data is kept

Your connections, folders and saved passwords are kept in one file, `converge.db`, in the same folder as the Converge program. On a Mac it is in `~/Library/Application Support/Converge` instead, the folder macOS gives programs for their data in your own Library (`~` is your home folder). Next to it are `converge.config`, which holds Converge's settings, and the `logs` folder.

The whole file is encrypted with your master password, so other programs see nothing readable in it. Saved passwords are encrypted a second time inside it. Nothing is sent anywhere.

To keep the file somewhere else, set the environment variable `CONVERGE_DB` to the full path of the file you want. An environment variable is a setting your system passes to programs when they start. `converge.config` and the logs move with the file.

To keep a copy, use **File** > **Back Up...** (see "Back up your connections").
