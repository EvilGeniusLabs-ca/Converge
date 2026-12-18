# Sessions

How an open connection is represented, shown, and managed. Replaces the 2025 ConnectionWindowManager design (a registry plus a tab manager), which was never exercised and was removed on 2026-09-30.

## What a session is

A **session** is one open use of a saved connection: an SSH shell, an RDP desktop, a VNC screen. It lives in `Converge.Sessions`, a project with no Avalonia in it, so sessions are tested without windows.

`Session` (abstract) gives every protocol the same shape:

- `ConnectAsync` and `DisconnectAsync`.
- `State`: New, Connecting, Connected, Disconnected, Failed. `Error` says why for Failed. `StatusText` says it in words.
- `Title` (the connection's name) and `Connection` (the saved connection it came from).
- `Ended(error)`: for a protocol to report that the server or the network ended the session.

A protocol subclasses `Session` and implements `OnConnectAsync` and `OnDisconnectAsync`; the base class keeps the state and the error right, including when connecting throws.

`ISessionFactory` makes the right kind of session for a connection's protocol. Until a protocol is built it gets a `PlaceholderSession`, which "connects" after a short pause and shows what it would connect to. Build order: SSH, RDP, VNC (Decisions.md).

## The session manager

`SessionManager` holds the open sessions in tab order and the one in front (`ActiveSession`).

- `OpenAsync(connection)`: SSH always creates, adds, and connects a new session, titled "web", "web (2)", and so on (the lowest free number). RDP and VNC switch to the connection's open session (reconnecting it if it had ended) and only create one when none is open (Decisions.md: SSH opens a new session every time). `FindAllOpen` gives every session of a connection; the list's Disconnect ends them all.
- `CloseAsync(session)`: disconnect and remove it; the neighbouring tab comes to the front.
- `CloseAllAsync()`: used when Converge closes.

## How it is shown

- The main window's `TabControl` is bound to `SessionManager.Sessions` and `ActiveSession`. Each tab header shows a state dot (green connected, amber connecting, red failed, grey disconnected), the title, and a close button.
- Every tab body is a `SessionHostView`: the protocol's own view, picked by the session's type from `Application.DataTemplates` in `App.axaml`, with an overlay while the session is not connected - "Connecting...", "Disconnected", or "Could not connect" with the reason - and a Reconnect button once it has ended. Adding a protocol means adding its view and one data template.
- With no sessions open, the area says "Double-click a connection to open it."

## Actions

- **Connect** (toolbar, File menu, right-click, double-click): open the selected connection, or switch to it.
- **Disconnect** (toolbar, File menu, the session menu, the tab's close button): disconnect the session and remove its tab or window. From the toolbar and File menu it is the session in front; right-click Disconnect on a connection does every open session of that connection. A session that ended on its own (dropped or failed) keeps its tab, showing the reason and Reconnect; one the remote ended cleanly (logout, `exit`) closes its tab.
- **Reorder**: drag a tab along the strip (`SessionManager.Move`); the tab in front stays in front.
- **Full Screen** (F11, the tab's corner button, the menu): pops the session out into a window of its own on the main window's monitor, full screen (`SessionWindowViewModel.DockWhenFullScreenEnds`); leaving full screen puts it back in its tab. The main window has no full-screen mode of its own.
- **Pop Out** (the tab's button and right-click menu, the full-screen bar's menu): the session moves into a window of its own (`SessionWindow`) and keeps running. `SessionManager` keeps popped-out sessions in `PoppedOut`, apart from the tabs; `All` is both. The windows have no owner, so each is its own entry in Alt+Tab and the taskbar. A popped-out window has a strip with the session's state, name, Full Screen, and Dock, a right-click menu on the strip, and its own F11 full screen with a bar at the top like mstsc's connection bar (`FullScreenSupport`).
- **Dock** (the popped-out window's button, right-click menu, and full-screen bar): the session goes back into a tab, at the end, in front.
- **The session menu** (Decisions.md: Session menus): one menu, built in code when it opens (`Views/SessionMenu.cs`), from a tab label, a popped-out window's strip, or anywhere on a full-screen bar. Full Screen or Exit Full Screen; Pop Out or Dock; Send Keys for RDP and VNC (`ISendsKeys`, `KeyCombination`; each protocol spells the keys its own way in `KeysFor`); Select All and Clear Scrollback for SSH; Reconnect (when it applies), Disconnect. No menu inside a session view: in RDP and VNC the right-click belongs to the remote, and in the SSH terminal right-click copies the selection or, with nothing selected, pastes.
- **Closing a popped-out window** closes its session, as the tab's X does. Connecting to a popped-out connection brings its window forward. Closing Converge counts and closes popped-out sessions too.
- **Closing Converge** with sessions connected asks first, then disconnects them all.

## Still to build

The protocols themselves, and appearance settings for session views (font, size, scaling).
