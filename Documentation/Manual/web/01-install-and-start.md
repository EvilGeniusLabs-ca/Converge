---
type: article
title: "Install and start Converge"
slug: "install-and-start"
book_slug: "converge-help"
chapter_slug: "getting-started"
position: 1
draft: false
---

This page helps you put Converge on your computer, start it, and set the master password that protects everything it saves.

## Put Converge where you can write

Converge does not install itself. On Windows and Linux it keeps its data file next to the program, so put it in a folder you can save files in.

1. Unpack the Converge download.
2. Move the Converge folder somewhere you own, such as your Documents folder, a tools folder or a USB stick.
3. If you want a shortcut, make one yourself on the Start menu, taskbar, Dock or desktop.

Avoid `C:\Program Files` and other folders that need administrator rights: Converge cannot save its data there.

On a Mac, Converge is an app, `Converge.app`: drag it into **Applications**. Its data file is kept in your own Library, not inside the app (see "Where your data is kept"), so replacing the app with a new version keeps your connections.

## Set the master password

The first time you start Converge, it asks you to choose a **master password**. Converge encrypts everything it stores with it: your connections, your folders and the passwords you save.

![The first thing Converge asks for: a master password.](../markdown/assets/set-master-password.png)

*The first thing Converge asks for: a master password.*

1. In **Master password**, enter the password you want.
2. In **Type it again**, enter it a second time.
3. Select **Set Password**.

The main window opens with an empty list. The status bar at the bottom says "Master password set. Everything Converge saves is encrypted with it."

Important: the master password cannot be recovered. If you forget it, nothing Converge has stored can be opened again, saved passwords included, and you start over with an empty list. Keep it somewhere safe, such as a password manager.

If you select **Cancel**, Converge closes without setting anything up.

## Unlock Converge

Every time you start Converge after that, it asks for the master password before it shows your connections.

1. In **Password**, enter your master password.
2. Select **OK**.

If the password is wrong, Converge says "Incorrect password. Please try again." Select **Cancel** to close Converge.

## Change the master password

1. Go to **File** > **Change Password**.
2. In **Current master password**, enter the password you use now.
3. In **New master password** and **Type it again**, enter the new one.
4. Select **Change Password**.

Converge says "Password changed successfully."

Important: a backup made before the change still opens only with the old password. Keep a note of the old password for as long as you keep those backups.

## The main window

![The main window: your connections on the left, open sessions in tabs on the right.](../markdown/assets/main-window.png)

*The main window: your connections on the left, open sessions in tabs on the right.*

- **Menu bar**: **File**, **Edit** and **Help**.
- **Toolbar**: **New**, **Delete**, **Edit**, **Connect** and **Disconnect**. The EvilGenius head at the far right opens the About window.
- **Connection list**: on the left, your folders and connections, with a filter box above them.
- **Session area**: on the right, where open connections appear as tabs.
- **Status bar**: along the bottom. It says what the last action did, for example "Added connection 'web-01'."

A button or menu entry that needs a selection is greyed out until you select the right thing. Hover over it to see what it needs.

To make the list wider or narrower, drag the line between the list and the session area. The button with three lines at the top left of the list folds the list away and brings it back. Converge remembers the width for next time.
