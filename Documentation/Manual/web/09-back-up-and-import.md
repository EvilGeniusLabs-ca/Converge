---
type: article
title: "Back up and bring in connections"
slug: "back-up-and-import"
book_slug: "converge-help"
chapter_slug: "your-data-and-settings"
position: 0
draft: false
---

This page helps you keep a safe copy of your connections, restore it, and bring in connections from another copy of Converge or from Remote Desktop Manager.

## Back up your connections

1. Go to **File** > **Back Up...**
2. Choose where to save the backup: another drive, a network folder, or anywhere you can save a file. Converge suggests a name with today's date, such as `converge-backup-2026-12-18.zip`.
3. Select **Save**.

The status bar says "Backed up to ..." and the file's place. Next time, Converge opens the folder you chose last.

The backup holds your whole list: connections, folders, saved passwords and settings. It stays encrypted, so it opens only with the master password you had when you made it.

## Restore a backup

Converge has no restore button. You put the backed-up file in place yourself.

1. Close Converge.
2. Unzip the backup. It holds one file, `converge.db`.
3. Put that `converge.db` in the Converge folder, next to the program, in place of the one there. Keep a copy of the one you replace, in case you want it back.
4. Start Converge and enter the master password the backup was made with.

On a Mac, the file goes in `~/Library/Application Support/Converge`, not next to the app. In Finder, go to **Go** > **Go to Folder...**, enter `~/Library/Application Support/Converge`, and select **Go**.

## Bring in connections from another copy of Converge

Use this to combine the lists from two computers, or to take connections from a backup without replacing your own.

1. Go to **File** > **Import...**
2. Choose a backup zip or a `converge.db` file, then select **Open**.
3. Enter the master password of that copy of Converge and select **OK**. If it is wrong, Converge asks again.

Everything comes in inside one new folder at the top of your list, named after the file and the date, such as "Imported - work-laptop 2026-12-18". The folders inside keep their arrangement. Nothing already in your list changes, and the file you imported from is not changed either.

Saved passwords come across too, protected again with your own master password.

To undo an import, delete that folder. You cannot import the file Converge has open.

## Bring in connections from Remote Desktop Manager

Converge can bring in the SSH, RDP and VNC connections from Remote Desktop Manager, made by Devolutions. Other kinds of entry, such as SFTP, websites and documents, are skipped, and the status bar says how many.

You need one file from Remote Desktop Manager, and a second one if you want the passwords:

- **The connections**: in Remote Desktop Manager, go to **File** > **Export** > **Export vault (.json)**. Select "Encrypt with the master key" and give it a password: the file is then protected while it sits on your disk.
- **The passwords (optional)**: go to **File** > **Export** > **Export vault (CSV)**, and save it as a zip with a password. This file holds every password in plain text, protected only by the zip's password.

Without the second file, each connection asks for its password the first time you open it. Select **Remember this password** to save it in Converge.

### Import the connections

1. In Converge, go to **File** > **Import from Remote Desktop Manager...**
2. Choose the `.json` file and select **Open**.
3. If the file is encrypted, enter the password you gave it and select **OK**. If it is wrong, Converge asks again.
4. Converge asks which folder to import into, and suggests **Remote Desktop Manager**. Enter a name and select **OK**.
   - If a folder with that name is already at the top of your list, the connections go into it, and folders of the same name inside it are combined.
   - Otherwise Converge makes a new folder.
5. Converge asks "Fill in the connection passwords?"
   - To skip the passwords, select **No**.
   - To fill them in, select **Yes**, choose the CSV zip, and enter its zip password.
6. Converge offers to delete the files you exported. Select **Yes** for each unless you still need it.

The status bar says how many connections came in, and how many passwords were filled in.

Important: delete the CSV zip once the import is done. Anyone who learns its zip password can read every password in it.

### What comes across

- Names, folders, hosts and ports.
- User names. An RDP domain account becomes `DOMAIN\user`.
- SSH key file locations, as Remote Desktop Manager had them.
- Passwords, when you give the CSV zip. Converge matches each password to its connection by folder, name and host. A password that matches no connection, or more than one, is left out, and the status bar says how many.

Importing the same file twice adds the connections twice.
