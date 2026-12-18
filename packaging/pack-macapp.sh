#!/usr/bin/env bash
#
# Wraps a published osx-* build in a macOS .app bundle. Ported from Thermalith's
# Pack-MacApp.sh.
#
# dotnet publish produces a bare executable; macOS needs a .app bundle (Info.plist,
# Contents/MacOS, Contents/Resources) before it shows an icon, opens from Finder,
# or sits in /Applications.
#
# Usage:
#   packaging/pack-macapp.sh <publish-dir>     writes <publish-dir>/Converge.app
#
# Called by build.sh for osx-* runtimes.

set -euo pipefail

publish_dir="${1:?usage: pack-macapp.sh <publish-dir>}"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

app_name="Converge"
executable="Converge"                  # the app project's assembly name
bundle_id="ca.evilgeniuslabs.converge"
icon="$root/packaging/macos/Converge.icns"
min_macos="11.0"

# One version for everything: <Version> in Directory.Build.props
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -1)"
version="${version:-0.1.0}"

# The bundle version must be digits and dots only; drop any -beta or +build suffix.
# The full version still shows in About.
bundle_version="${version%%-*}"
bundle_version="${bundle_version%%+*}"

[[ -x "$publish_dir/$executable" ]] || { echo "error: $publish_dir/$executable not found (publish first)" >&2; exit 1; }
[[ -f "$icon" ]] || { echo "error: icon not found at $icon" >&2; exit 1; }

app="$publish_dir/$app_name.app"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"

# The single-file executable carries the runtime and native libraries inside it
cp "$publish_dir/$executable" "$app/Contents/MacOS/$executable"
chmod +x "$app/Contents/MacOS/$executable"
cp "$icon" "$app/Contents/Resources/Converge.icns"

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>                  <string>$app_name</string>
    <key>CFBundleDisplayName</key>           <string>$app_name</string>
    <key>CFBundleIdentifier</key>            <string>$bundle_id</string>
    <key>CFBundleExecutable</key>            <string>$executable</string>
    <key>CFBundleIconFile</key>              <string>Converge</string>
    <key>CFBundleVersion</key>               <string>$bundle_version</string>
    <key>CFBundleShortVersionString</key>    <string>$bundle_version</string>
    <key>CFBundlePackageType</key>           <string>APPL</string>
    <key>CFBundleInfoDictionaryVersion</key> <string>6.0</string>
    <key>LSMinimumSystemVersion</key>        <string>$min_macos</string>
    <key>LSApplicationCategoryType</key>     <string>public.app-category.utilities</string>
    <key>NSHighResolutionCapable</key>       <true/>
</dict>
</plist>
PLIST

printf 'APPL????' > "$app/Contents/PkgInfo"

# Ad-hoc signature, so the bundle is sealed and opens from Finder on Apple Silicon.
# Not a Developer ID signature: users still right-click > Open the first time.
if command -v codesign >/dev/null 2>&1; then
    codesign --force --deep --sign - "$app" >/dev/null 2>&1 \
        && echo "    ad-hoc signed" \
        || echo "    warning: ad-hoc codesign failed (bundle still usable locally)"
fi

echo "    assembled $app (v$version, bundle $bundle_version)"
