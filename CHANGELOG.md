# Changelog

All notable changes to Converge are recorded here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project aims to follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html) once it reaches 1.0.

## [Unreleased]

## [0.5.1] - 2026-12-28

The same program as 0.5.0, signed.

### Added
- **Signed releases** - the Windows exe is signed with the EvilGeniusLabs.ca code-signing certificate (Authenticode), and every release has `SHA256SUMS` and `SHA256SUMS.asc`, signed with the EvilGeniusLabs.ca GPG release key. How to check a download is in the readme, under "Verify your download".

### Fixed
- **Packages built from a folder that had been run** no longer pick up a `converge.db` left there. Release builds start clean, so 0.5.0's downloads were not affected.

## [0.5.0] - 2026-12-18

The first public release, a preview. Builds for Windows (x64), Linux (x64 and arm64) and macOS (Apple silicon and Intel), each self-contained: no .NET install needed.

### Added
- **Connection organiser** - connections in a folder tree, with a filter by name or host, right-click menus, rename, duplicate, several selected at once, drag and drop for connections and folders, Move to Folder, and keyboard shortcuts.
- **Encrypted database** - the whole database file is encrypted with the master password, and saved passwords and key passphrases are encrypted a second time inside it. No account, no cloud.
- **Backup and import** - File > Back Up makes a zip of the database; File > Import brings in the connections from another Converge database or backup, into a folder of their own.
- **SSH** - terminal sessions, several per connection, with password or key file sign-in, host key checks, copy and paste, and text size per connection.
- **RDP** - embedded Remote Desktop with certificate checks the way Windows' own client checks them, a desktop that follows the tab's size, scaling, and support for servers back to Windows 7 (older servers are stretched to fit, with an offer to reconnect at the new size). The graphics pipeline with H.264 is on by default (Auto) where the computer can decode H.264, which today means Windows.
- **VNC** - embedded VNC with the VNC password or a username and password. Encrypted when the server offers VeNCrypt with a certificate, checked like RDP's; otherwise the tab shows an open lock and says the session is not encrypted. Servers that cannot resize are stretched to fit.
- **Mac Screen Sharing** - a Mac protocol for macOS Screen Sharing, signing in with the Mac account (Apple's login, which protects the password) or the VNC password. The session itself is not encrypted.
- **Sessions in tabs** - pop out to their own window, full screen (F11) with a bar at the top, a session menu, and Send Keys (also a keyboard button on the full-screen bar).
- **System keys** - Alt+Tab, the Windows key and similar keys go to the remote desktop while a session has the keyboard: on Windows through a keyboard hook, on macOS through an event tap (needs Accessibility permission), on Linux through an X11 keyboard grab. On a Mac, Cmd becomes the Windows key or Ctrl, chosen in Settings.
- **Display and quality** - per-connection settings for desktop size, scaling, colours, picture quality, the graphics pipeline, and the terminal font.
- **Connection Information** - a window showing how a remote desktop streams: data received, frames drawn and processor use.
- **Remote clipboard** - RDP carries text, images, and files both ways; VNC carries text. Can be turned off per connection.
- **Import from Remote Desktop Manager** - connections and folders from its JSON export, plain or encrypted, with passwords filled in from its CSV export zip.
- **Sessions remembered** - each connection reopens the way it was left (tab, own window, or full screen), and the sessions open when Converge closed are offered at the next start.
- **Settings and logs** - daily log files at Info by default, with Detailed, Debug and Off; how many days to keep them.
- **Data location** - `converge.db` next to the executable on Windows and Linux; on macOS in `~/Library/Application Support/Converge`. `CONVERGE_DB` names another path.
- **Linux menu entry** - the Linux download has `install.sh`, which adds Converge to the applications menu and the desktop (`--remove` takes it away).
- **About** - version, licence, a Donate link, and the third-party notices for everything Converge includes.

[Unreleased]: https://github.com/EvilGeniusLabs-ca/Converge/compare/v0.5.0...HEAD
[0.5.0]: https://github.com/EvilGeniusLabs-ca/Converge/releases/tag/v0.5.0
