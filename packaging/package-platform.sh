#!/usr/bin/env bash
#
# Builds the download for one published runtime. Ported from Thermalith's
# Package-Platform.sh.
#
#   win-*    Converge-<version>-<rid>.zip
#   linux-*  Converge-<version>-<rid>.tar.gz  (keeps the executable bit; install.sh adds the menu entry)
#   osx-*    Converge-<version>-<rid>.dmg     (Converge.app beside an Applications link; macOS only)
#
# Packages go to artifacts/packages/, outside the publish folder, so a package is
# never swept into the next one. Debug symbols (.pdb) are left out, and so is any
# converge.db: running Converge from a publish folder leaves one there, and a
# package built on a desktop must never carry someone's connection list.
#
# Usage:
#   packaging/package-platform.sh <rid> <publish-dir>
#
# Called by build.sh after each publish.

set -euo pipefail

rid="${1:?usage: package-platform.sh <rid> <publish-dir>}"
publish_dir="${2:?usage: package-platform.sh <rid> <publish-dir>}"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
out="$root/artifacts/packages"
mkdir -p "$out"

version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -1)"
version="${version:-0.1.0}"
name="Converge-$version-$rid"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

case "$rid" in
    win-*)
        # zip if installed; otherwise bsdtar, which Arch has (libarchive) and Windows 10+
        # ships as System32/tar.exe (Git Bash's own tar is GNU tar and cannot write zip)
        if command -v zip > /dev/null; then
            ( cd "$publish_dir" && zip -qr "$tmp/$name.zip" . -x '*.pdb' -x 'converge.db*' -x 'Converge.app/*' )
        else
            bsdtar_cmd="$(command -v bsdtar || true)"
            if [[ -z "$bsdtar_cmd" && -n "${SYSTEMROOT:-}" ]]; then
                bsdtar_cmd="$(cygpath -u "$SYSTEMROOT")/System32/tar.exe"
            fi
            [[ -n "$bsdtar_cmd" && -x "$bsdtar_cmd" ]] || { echo "error: need zip or bsdtar to make $name.zip" >&2; exit 1; }
            ( cd "$publish_dir" && "$bsdtar_cmd" -a -cf "$tmp/$name.zip" --exclude '*.pdb' --exclude 'converge.db*' --exclude 'Converge.app' . )
        fi
        mv "$tmp/$name.zip" "$out/"
        echo "    packaged $out/$name.zip"
        ;;
    linux-*)
        # install.sh adds the menu entry and desktop shortcut; converge.png is its icon
        cp "$root/packaging/linux/install.sh" "$publish_dir/install.sh"
        chmod +x "$publish_dir/install.sh"
        cp "$root/src/Converge/Assets/icon.png" "$publish_dir/converge.png"
        tar --exclude='*.pdb' --exclude='converge.db*' -czf "$tmp/$name.tar.gz" -C "$publish_dir" .
        mv "$tmp/$name.tar.gz" "$out/"
        echo "    packaged $out/$name.tar.gz"
        ;;
    osx-*)
        # hdiutil only exists on a Mac; elsewhere the .app is still built
        if [[ "$(uname -s)" != "Darwin" ]]; then
            echo "    skipping .dmg (not running on macOS)"
            exit 0
        fi
        [[ -d "$publish_dir/Converge.app" ]] || { echo "error: no Converge.app in $publish_dir (run pack-macapp.sh first)" >&2; exit 1; }
        stage="$tmp/stage"
        mkdir -p "$stage"
        cp -R "$publish_dir/Converge.app" "$stage/Converge.app"
        ln -s /Applications "$stage/Applications"
        hdiutil create -quiet -volname "Converge $version" -srcfolder "$stage" -ov -format UDZO "$tmp/$name.dmg"
        mv "$tmp/$name.dmg" "$out/"
        echo "    packaged $out/$name.dmg"
        ;;
    *)
        echo "    no packaging rule for $rid - skipped"
        ;;
esac
