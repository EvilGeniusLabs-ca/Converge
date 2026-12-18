# Glossary

Plain-language definitions of terms coined for Converge. Every coined term gets an entry here in the same commit that introduces it.

- **Certificate** - what an RDP or VNC server shows to prove which computer it is; it says who made it and when it runs out. Converge asks before trusting one it has not seen, and warns when one changes.
- **Connection** - a saved remote host entry (SSH, RDP, or VNC) with its address, credentials, and settings, stored in the local database.
- **Connection Information window** - a small window, opened from the gauge on an RDP or VNC tab or the session menu, showing data received, frames drawn and processor use, now, on average and at peak.
- **Folder** - a grouping of connections in the tree on the left of the main window. Folders can nest.
- **Graphics pipeline** - the newer way Windows sends its screen over RDP, as compressed video (H.264). A per-connection setting: Auto, On or Off.
- **Host key** - the long code that identifies an SSH server. Converge shows it at the first connection and warns if it changes.
- **Key file** - a file that proves who you are to an SSH server, used instead of a password, optionally protected by a passphrase.
- **Master password** - the password entered at startup. It unlocks the database file, which is encrypted as a whole, and the saved passwords inside it.
- **Placeholder session** - a stand-in session for a protocol that is not built yet. It pretends to connect and shows what it would connect to, so tabs and Connect/Disconnect work before the real protocol exists.
- **Session** - one open use of a saved connection (an SSH shell, an RDP desktop, a VNC screen), shown in a tab. It can be connecting, connected, disconnected, or failed; a disconnected session keeps its tab so it can reconnect. See [sessions.md](sessions.md).
- **Session manager** - the part of Converge that holds the open sessions in tab order and knows which one is in front.
- **Session menu** - the one right-click menu for a session, opened from its tab, its popped-out window's strip, or the full-screen bar.
- **Terminal** - a window where you type commands and see what they print; what an SSH session shows.
- **Vault** - the part of Converge that holds the key made from the master password while the app is unlocked, and the only part that encrypts or decrypts saved passwords and key passphrases.
