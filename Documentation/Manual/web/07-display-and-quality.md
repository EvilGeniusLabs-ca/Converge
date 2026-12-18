---
type: article
title: "Change how a session looks"
slug: "change-how-a-session-looks"
book_slug: "converge-help"
chapter_slug: "sessions"
position: 3
draft: false
---

This page helps you set the text size in a terminal, the size and sharpness of a remote desktop, and how much data a session uses.

Each connection has its own **Display and quality** settings, at the bottom of the connection editor. Each setting starts at **Default**, and says in brackets what the default is, such as **Default (14 pt)**.

To change them:

1. Select the connection and select **Edit**. For an open session, you can also right-click its tab and select **Edit Connection...**
2. Under **Display and quality**, choose the settings you want.
3. Select **Save**.

Most changes reach an open session at once. A change that needs a new connection, such as the colours, shows a bar over the session: "A changed setting takes effect when this session reconnects. Reconnect now?" Select **Reconnect**, or **Later** to wait until the next time you connect.

![Display and quality settings for an RDP connection.](../markdown/assets/editor-rdp.png)

*Display and quality settings for an RDP connection.*

## SSH: text in the terminal

- **Font**: the fixed-width fonts on your computer. A terminal needs every character the same width, so only those are listed.
- **Font size**: in points. Ctrl+plus and Ctrl+minus in the terminal change it too, and Converge remembers what you choose.

## RDP: Windows desktops

- **Desktop size**: **Fit the tab**, a fixed size such as **1920 x 1080**, or **Custom...** with a **Width** and **Height** of your own, from 200 to 8192 pixels. A fixed size is stretched to fit the tab.
- **Scaling**: how big text and controls look. **Automatic (this monitor's scaling)** follows your monitor. Or choose from 100% to 500%, which the remote computer draws the way Windows display scaling does.
- **Colours**: **Highest Quality (32 bit)**, **True Color (24 bit)**, **High Color (16 bit)** or **High Color (15 bit)**, as in Windows' own Remote Desktop client.
- **Graphics pipeline**: a newer way for Windows to send its screen, as compressed video (H.264). It makes moving pictures smoother.
  - **Auto**, the default, turns it on when your computer can decode H.264, and says which it chose: "On: this computer decodes H.264" or "Off: no H.264 decoder on this computer".
  - **On** and **Off** set it yourself.

Important: if the picture draws wrongly or the session keeps dropping, set **Graphics pipeline** to **Off** for that connection.

For an older Windows computer that cannot resize its desktop, the editor says so: a new desktop size takes effect when the session reconnects, and scaling does not apply.

## VNC: Linux and other desktops

- **Desktop size** and **Scaling**: as for RDP, but only on servers that can resize, such as TigerVNC. Other servers keep their own size. **Automatic (one to one)** shows the remote desktop at its own size.
- **Colours**: **Full colour**, **16-bit colour** or **256 colours**.
- **Picture quality**: **Best**, **High**, **Medium**, **Low** or **Lowest**. It sets how finely photos and video are compressed, in full colour.

## Mac: Screen Sharing

- **Colours**: **Full colour** or **16-bit colour**.
- **Picture quality**: as for VNC.

The Mac sets its own screen size and scaling. On the Mac, go to **System Settings** > **Displays**.

## Use less data on a slow connection

A smaller desktop, fewer colours or a lower picture quality send less data. Try them when a session is slow over a mobile connection or a distant network. The Connection Information window (see "Arrange tabs and windows") shows how much data a session receives, so you can compare.
