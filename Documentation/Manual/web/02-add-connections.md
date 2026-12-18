---
type: article
title: "Add and change connections"
slug: "add-and-change-connections"
book_slug: "converge-help"
chapter_slug: "connections"
position: 0
draft: false
---

This page helps you save the computers you connect to, and change, copy or delete them later.

## Add a connection

1. Select **New** on the toolbar. You can also go to **File** > **New Connection**, or press Ctrl+N (Cmd+N on a Mac).
2. In **Protocol**, choose how to reach the computer:
   - **SSH** for a terminal on a Linux server or similar.
   - **RDP** for a Windows desktop, or a Linux desktop that offers Remote Desktop.
   - **VNC** for a Linux desktop or another VNC server.
   - **Mac** for a Mac, through its Screen Sharing.
3. In **Connection Name**, enter the name you want to see in the list.
4. In **Host or IP**, enter the computer's network name or its address, such as `office-pc.example.lan` or `10.0.0.21`.
5. Leave **Port** as it is unless the computer uses a different one. Converge fills it in for the protocol: 22 for SSH, 3389 for RDP, 5900 for VNC and Mac.
6. In **Username**, enter the account you sign in with. For a Windows domain account, enter it as `DOMAIN\user`.
7. Fill in how to sign in (see the next section).
8. Select **Save**.

The connection appears in the list, with an icon for its protocol. If a folder was selected, the new connection goes into that folder.

![The connection editor for a new SSH connection.](../markdown/assets/editor-ssh.png)

*The connection editor for a new SSH connection.*

## Choose how to sign in

**Password.** Enter it in **Password**, or leave the box empty. With no saved password, Converge asks for it each time you connect.

**Key file (SSH only).** Some SSH servers let you sign in with a key file instead of a password. A key file is a small file that proves who you are, made with a tool such as `ssh-keygen`.

1. In **Authentication Type (SSH only)**, choose **Key File**.
2. Next to **Private Key File**, select **Browse...** and choose the file.
3. If the key has a passphrase, enter it in **Passphrase (if any)**.

Converge encrypts saved passwords and passphrases with your master password.

## Other settings in the editor

- **Share the clipboard with the remote desktop** (RDP, VNC and Mac): on unless you clear it. See "Copy and paste between computers".
- **Display and quality**: how the session looks and how much data it uses. See "Change how a session looks".
- **Notes**: anything you want to remember about this computer.

## Change a connection

1. Select the connection in the list.
2. Select **Edit** on the toolbar. You can also go to **File** > **Edit Connection**, or right-click the connection (Control-click on a Mac) and select **Edit Connection**.
3. Change what you need.
4. Select **Save**.

If the connection is open, most display changes reach the session at once. A change that needs a new connection asks first (see "Change how a session looks").

## Rename a connection

1. Select the connection.
2. Press F2, or go to **File** > **Rename**.
3. Enter the new name and select **OK**.

Only the name changes.

## Copy a connection

Copying is useful when several computers share most of their settings.

1. Select the connection.
2. Go to **File** > **Duplicate Connection**, or right-click it and select **Duplicate Connection**.
3. The editor opens on a copy. Change what differs, such as the name and host.
4. Select **Save**.

The copy goes into the same folder as the original, saved passwords included. If you select **Cancel**, nothing is added.

## Delete a connection

1. Select the connection.
2. Select **Delete** on the toolbar, or press Delete (Cmd+Backspace on a Mac).
3. Converge asks "Delete the connection '...'? This cannot be undone." Select **Delete**.

The connection is removed from the list. Pressing Enter in this question selects **Cancel**, so a stray key press never deletes anything.
