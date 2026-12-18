---
type: article
title: "Copy and paste between computers"
slug: "copy-and-paste"
book_slug: "converge-help"
chapter_slug: "sessions"
position: 2
draft: false
---

This page helps you move text, pictures and files between your computer and a remote desktop.

For RDP, VNC and Mac sessions, what you copy on your computer can be pasted on the remote desktop, and the other way round. You copy and paste as you normally do; Converge carries the clipboard across.

- **RDP** carries text, pictures and files, several files at once, both ways.
- **VNC and Mac** carry text only. That is all the VNC standard carries.

What you copy on your computer goes to the session you switch to next, not to every open session at once. A copy made on the remote desktop reaches your computer's clipboard straight away.

Rich content does not cross yet. Copying text with a picture in it, from Word or a web page, brings the text only. Plain text, a picture on its own, and files all work.

## Copy files to the remote desktop

1. On your computer, copy the files in File Explorer, Finder or your file manager.
2. Switch to the RDP session.
3. Paste where you want them on the remote desktop.

The remote computer pulls each file across as it pastes.

## Copy files from the remote desktop

**On Windows:**

1. Copy the files on the remote desktop.
2. Paste them in File Explorer or on your desktop.

Nothing crosses the network until you paste, and File Explorer shows its usual progress. Copying a large file on the remote desktop and never pasting it costs nothing.

**On Linux and macOS:**

1. Copy the files on the remote desktop.
2. Right-click the session's tab and select **Save Copied Files...**
3. Choose a folder.

The status bar shows the progress, then says how many files were saved. **Save Copied Files...** works on Windows too, if you would rather save to a folder than paste.

Important: while files are pasting from the remote desktop, do not copy anything else on the remote desktop until they finish. Windows stops pulling a file when the remote clipboard changes. Copying on your own computer is safe: Converge holds that copy back until the paste is done.

## Keep a session's clipboard to itself

For a computer you do not trust with your clipboard, turn sharing off:

1. Select the connection and select **Edit**.
2. Clear **Share the clipboard with the remote desktop**.
3. Select **Save**.
