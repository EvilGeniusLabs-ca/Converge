# Design

Converge is an Avalonia desktop application for managing and opening remote connections (SSH, RDP and VNC) from one window.

## Structure

- `Converge` - the desktop application: views, view models, and the services that manage open connections.
- `Converge.Data` - the EF Core data layer over a local SQLite database: connections, folders, settings, and the credential encryption.

## Components

- Sessions, tabs, and the session manager - see [sessions.md](sessions.md).
- User-facing behaviour - see the user manual, [Manual/markdown/](Manual/markdown/).

