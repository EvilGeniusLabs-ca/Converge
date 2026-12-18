using Converge.Data;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Converge.Data
{
    public class Connection
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; }

        public string Protocol { get; set; } = string.Empty; // e.g., SSH, RDP, VNC
        public string Username { get; set; } = string.Empty;

        public string AuthType { get; set; } = string.Empty; // e.g., Password, Key File
        public string? Password { get; set; }       // encrypted by Vault
        public string? KeyFilePath { get; set; }
        public string? KeyPassphrase { get; set; }  // encrypted by Vault

        public string? Notes { get; set; }

        // RDP and VNC: the remote desktop's clipboard is synced with the local one
        // (Decisions.md: Remote clipboard). On unless turned off for this connection.
        public bool SyncClipboard { get; set; } = true;

        // RDP: the server cannot resize its desktop or apply the display scaling
        // (Windows 7, xrdp before 0.10). Learned by the session, not edited; the
        // desktop then opens at the tab's size before scaling and the picture is
        // stretched to fill the tab (Decisions.md: Old RDP servers).
        public bool RdpFixedDesktop { get; set; }

        // Appearance and connection quality for this connection
        // (Documentation/Internal/appearance.md). Each is null for "use the
        // default" (AppearanceService); a value overrides the default.

        // SSH: the terminal's font family (null default: Converge's list of
        // fixed-width fonts) and size in points
        public string? TerminalFont { get; set; }
        public double? TerminalFontSize { get; set; }

        // RDP and VNC: scaling in percent, 0 for Automatic (follow the monitor)
        public int? Scale { get; set; }

        // RDP and VNC: the remote desktop's size in pixels; 0 x 0 fits the tab
        public int? DesktopWidth { get; set; }
        public int? DesktopHeight { get; set; }

        // RDP: 15, 16, 24 or 32 bits; VNC: 8 (256 colours), 16 or 32 (full colour)
        public int? ColourDepth { get; set; }

        // VNC: JPEG quality for Tight, 0 to 100
        public int? PictureQuality { get; set; }

        // RDP: the graphics pipeline (rdp.md: Graphics pipeline with H.264)
        public bool? GraphicsPipeline { get; set; }

        // How this connection's session was last shown, restored when it opens again
        // (appearance.md: Persistence - always on, not a setting): null for a tab,
        // "Window" for popped out, "FullScreen". Kept by Converge, not edited.
        public string? LastView { get; set; }

        // A popped-out window's last place: position in screen pixels, size in the
        // window's own units. Null until a window has been closed once.
        public int? WindowX { get; set; }
        public int? WindowY { get; set; }
        public int? WindowWidth { get; set; }
        public int? WindowHeight { get; set; }

        public DateTime LastUpdated { get; set; } = DateTime.UtcNow;

        public int? FolderId { get; set; }
        public Folder? Folder { get; set; }
        public int Order { get; set; }
    }
}
