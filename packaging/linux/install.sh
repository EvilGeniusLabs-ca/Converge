#!/usr/bin/env bash
#
# Adds Converge to the applications menu and puts a shortcut on the desktop,
# for the folder this script sits in. Run it again after moving the folder.
#
#   ./install.sh            add the menu entry and the desktop shortcut
#   ./install.sh --remove   take them away again
#
# Nothing is copied: the launcher points at Converge in this folder.

set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
apps="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
icons="${XDG_DATA_HOME:-$HOME/.local/share}/icons/hicolor/512x512/apps"
desktop_dir="$(xdg-user-dir DESKTOP 2>/dev/null || echo "$HOME/Desktop")"
entry="ca.evilgeniuslabs.Converge.desktop"

if [[ "${1:-}" == "--remove" ]]; then
    rm -f "$apps/$entry" "$icons/converge.png" "$desktop_dir/$entry"
    command -v update-desktop-database >/dev/null && update-desktop-database "$apps" || true
    echo "Converge removed from the menu and the desktop."
    exit 0
fi

[[ -x "$here/Converge" ]] || chmod +x "$here/Converge"

mkdir -p "$apps" "$icons"
cp "$here/converge.png" "$icons/converge.png"

cat > "$apps/$entry" <<EOF
[Desktop Entry]
Type=Application
Name=Converge
GenericName=Remote Connections
Comment=SSH, RDP and VNC connections in one window
Exec="$here/Converge"
Path=$here
Icon=converge
Terminal=false
Categories=Network;RemoteAccess;
EOF
chmod +x "$apps/$entry"
command -v update-desktop-database >/dev/null && update-desktop-database "$apps" || true

if [[ -d "$desktop_dir" ]]; then
    cp "$apps/$entry" "$desktop_dir/$entry"
    chmod +x "$desktop_dir/$entry"
    # GNOME will only launch a desktop file it has been told to trust
    command -v gio >/dev/null && gio set "$desktop_dir/$entry" metadata::trusted true 2>/dev/null || true
fi

echo "Converge added to the applications menu${desktop_dir:+ and the desktop}."
