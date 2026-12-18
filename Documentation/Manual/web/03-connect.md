---
type: article
title: "Connect to a computer"
slug: "connect-to-a-computer"
book_slug: "converge-help"
chapter_slug: "connections"
position: 1
draft: false
---

This page helps you open a connection, sign in, and close it again when you are done.

## Open a connection

Double-click the connection in the list. You can also select it and then select **Connect** on the toolbar, go to **File** > **Connect**, or right-click it and select **Connect**.

The connection opens as a tab in the session area. While it connects, the tab says "Connecting...". When it is ready, the status bar says "Connected to '...'."

What happens when the connection is already open depends on the protocol:

- **SSH** opens a new session every time. The tabs are told apart as "web-01", "web-01 (2)", and so on.
- **RDP, VNC and Mac** open once. Opening the connection again takes you to its tab, or brings its window to the front if it has one of its own.

## Enter a password that is not saved

If the connection has no saved password, Converge asks for it.

![Converge asks for a password that is not saved.](../markdown/assets/connection-password.png)

*Converge asks for a password that is not saved.*

1. Enter the password.
2. To save it with the connection, select **Remember this password**.
3. Select **OK**.

Converge saves the password only if the sign-in works, so a mistyped password is never kept. If you leave **Remember this password** clear, Converge asks again next time.

Select **Cancel** to stop. Nothing opens, and the status bar says "Connection to '...' cancelled."

## Check that it is the computer you expect

The first time you connect to a computer, Converge shows what identifies it and asks whether to trust it. For an SSH server this is its **host key**: a long code unique to that server. For an RDP or VNC server it is a **certificate**, which does the same job and also says who made it and when it runs out.

![The first connection to an SSH server.](../markdown/assets/trust-host-key.png)

*The first connection to an SSH server.*

Nothing is sent to the computer, your password included, until you say yes.

- Select **Yes** to trust it and connect. Converge remembers your answer, so later connections go straight in.
- Select **No** to stop without connecting.

If you can, check the code against the computer itself, or ask the person who looks after it.

Most Windows computers make their own Remote Desktop certificate, which no one has vouched for. That is normal, and Converge says so. A certificate issued for that computer's name by an authority your computer already trusts is accepted without asking, as Windows' own Remote Desktop client does.

### When the key or certificate changes

If a computer you trusted shows a different key or certificate later, Converge starts its question with "WARNING" and shows the old and the new.

A change can be harmless. Windows replaces its own Remote Desktop certificate about every six months, and Converge tells you whether the old one had run out. A reinstalled server gets a new SSH key.

Important: if you cannot explain the change, select **No**. Someone may be listening in on the connection.

## When a connection cannot open

If Converge cannot connect, the tab says "Could not connect" and why. Select **Reconnect** to try again.

![A session that could not connect.](../markdown/assets/could-not-connect.png)

*A session that could not connect.*

Each tab shows how its session stands:

- A plug: connected.
- A broken circle: connecting.
- A warning triangle: could not connect.
- A crossed-out plug: disconnected.

Hover over the icon to see it in words. For what to try next, see "When something goes wrong".

## Disconnect

Select **Disconnect** on the toolbar, or select the X on the tab. The session ends and its tab closes. To disconnect a session in its own window, close the window.

**File** > **Disconnect** and the toolbar's **Disconnect** act on the tab in front. To end every open session of one connection, right-click it in the list and select **Disconnect**.

A session that drops by itself, because the network failed or the computer restarted, keeps its tab with **Reconnect**. A session you end from the other side, for example by typing `exit` in a terminal, closes its tab.

## Close Converge with sessions open

When you close Converge with sessions still connected, it asks first, then disconnects them all.

The next time you start Converge, it offers to open them again: "These sessions were open when Converge last closed: ... Reopen them?" Select **Yes** and each one opens the way you left it, in its tab, in its own window, or full screen.
