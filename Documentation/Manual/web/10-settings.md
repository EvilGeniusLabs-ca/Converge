---
type: article
title: "Change Converge's settings"
slug: "settings"
book_slug: "converge-help"
chapter_slug: "your-data-and-settings"
position: 1
draft: false
---

This page helps you set how much Converge writes to its log and, on a Mac or Linux, how it handles the keyboard. How each session looks is set on its connection instead (see "Change how a session looks").

To open the settings, go to **Edit** > **Settings...**, or press Ctrl+comma (Cmd+comma on a Mac). Make your changes, then select **Save**.

![Settings, as shown on a Mac. Windows shows only the Logging part.](../markdown/assets/settings.png)

*Settings, as shown on a Mac. Windows shows only the Logging part.*

## Logging

Converge keeps a **log**: a text file a day saying what it did, such as which sessions opened and what went wrong. If you ask for help with a problem, the log is what to send.

**Log level** sets how much goes in:

- **Info**: Converge starting and stopping, each session opened and closed by its name only, and anything that failed. This is the default.
- **Detailed**: adds where each session goes (host, port and user) and what Converge agreed with the server.
- **Debug**: adds everything sent and received, keys included. Use it only while chasing a problem, then set it back: the files grow quickly.
- **Off**: nothing is written, not even a crash. Converge asks whether to delete the log files already there.

Passwords are never written to the log, at any level.

**Keep logs for (days, 0 = forever)** sets how long log files are kept. The default is 14 days. Converge may ask to restart so the change applies everywhere.

To see the log files, go to **Help** > **Open Log Folder**.

## Keyboard (Mac and Linux)

- **Cmd key on a Windows or Linux desktop** (Mac only): what the Cmd key becomes on a remote desktop that is not a Mac. See "Choose what Cmd does on a Mac".
- **Tell me when keys such as Alt+Tab cannot be sent to the remote desktop**: shows a notice when Converge cannot take the system keys. Clearing it, or selecting **Don't show this again** in the notice, stops the notice. See "Send keys your computer keeps for itself".

## Help and About

- **Help** > **Help**, or F1, opens this manual on evilgeniuslabs.ca.
- **Help** > **About Converge**, or the EvilGenius head at the right of the toolbar, shows the version, the licence and links. While it is open it plays the EvilGeniusLabs theme, and the music stops when you close it. **Third-party notices** lists the software Converge includes, with its licences.
