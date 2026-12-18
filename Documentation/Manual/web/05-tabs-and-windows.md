---
type: article
title: "Arrange tabs and windows"
slug: "arrange-tabs-and-windows"
book_slug: "converge-help"
chapter_slug: "sessions"
position: 1
draft: false
---

This page helps you lay out your sessions: in tabs, in windows of their own, or filling the screen.

![Each tab has buttons for connection information (remote desktops only), full screen, pop out and close.](../markdown/assets/session-tabs.png)

*Each tab has buttons for connection information (remote desktops only), full screen, pop out and close.*

## Move and close tabs

- To change the order, drag a tab along the row of tabs.
- To close a tab, select the X on the tab. This disconnects the session.

## Give a session its own window

To put a session in a window of its own, select the pop-out button on its tab (a box with an arrow), or right-click the tab and select **Pop Out**.

The session keeps running. Its window shows on the taskbar and in Alt+Tab, so you can put sessions side by side or one on each monitor.

To put it back in a tab, select the dock button on the window's top strip (an arrow into a tray), or right-click the strip and select **Dock**. Closing the window disconnects the session.

## Fill the screen with a session

Press F11, select the full-screen button on the tab (four corners), or right-click the tab and select **Full Screen**. Only the session shows. Converge's main window stays a normal window behind it, so your connection list is still in reach.

F11 always works, even inside a session; it is never sent to the remote computer. Press F11 again to go back to the tab or window the session came from.

### The full-screen bar

In full screen, a bar at the top of the screen shows for two seconds, then hides until you move the pointer to the top edge. From left to right:

- **Pin**: keeps the bar showing.
- **The session's name**: right-click it, or anywhere on the bar, for the session menu.
- **Connection information** (remote desktops only).
- **Send Keys** (remote desktops only): a keyboard button for Ctrl+Alt+Del and the rest.
- **Minimize**.
- **Back to the window**: leaves full screen.
- **Dock**: puts the session back in a tab in the main window.
- **Close**: disconnects the session and closes it.

## Use the session menu

Right-click a tab, the top strip of a session's own window, or the full-screen bar. The same menu shows in all three places:

- **Full Screen** or **Exit Full Screen**.
- **Pop Out** or **Dock**.
- **Edit Connection...**: the connection's settings. Display changes reach the open session at once.
- **Connection Information...** (remote desktops only).
- **Send Keys** (remote desktops only).
- **Save Copied Files...** (RDP, when files are copied on the remote desktop; see "Copy and paste between computers").
- **Select All**, **Clear Scrollback**, **Larger Text** and **Smaller Text** (SSH only).
- **Reconnect**, when the session has dropped.
- **Disconnect**.

There is no menu inside the session itself. A right-click there belongs to the remote desktop, or copies and pastes in a terminal.

## See how a remote desktop is streaming

The **Connection Information** window shows how much data the remote desktop is sending and how smoothly it draws. It helps when a session feels slow. To open it, select the gauge button on the tab, or select **Connection Information...** on the session menu.

![The Connection Information window for an RDP session.](../markdown/assets/connection-information.png)

*The Connection Information window for an RDP session.*

- **Received (Mbit/s)**: how much data arrives each second.
- **Frames drawn a second**: how often the picture changes.
- **Converge's processor (%)**: how hard your computer works to draw it.

Each shows the last second (**Now**), and the **Average** and **Peak** while the screen was changing. Below them are the settings the figures were taken under, such as the desktop size, the colours and the graphics pipeline.

- **Start Over**: begins the average and peak again from now.
- **Copy**: copies the settings and figures as text, to paste into a message or a note.
- **Close**: closes the window.

The window stays on top of other windows and does not take the keyboard, so you can watch it while you work in the session.

## What Converge remembers

- Each connection opens the way you last left it: in a tab, in its own window at the same place, or full screen.
- The main window opens where it was, at the same size.
- The connection list opens at the same width, with the same folders open.
