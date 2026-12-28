#!/usr/bin/env bash
# Turns a Linux desktop package (from package-desktop.sh) into a Debian package.
#
#   scripts/package-deb.sh HealthMonitor-<version>-linux-<x64|arm64>.zip <output-folder>
#
# The app goes to /usr/lib/healthmonitor, with a `healthmonitor` command, a menu entry and an icon.
set -euo pipefail

ZIP="${1:?usage: package-deb.sh <linux package zip> <output-folder>}"
OUT="${2:?usage: package-deb.sh <linux package zip> <output-folder>}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
mkdir -p "$OUT"; OUT="$(cd "$OUT" && pwd)"

PKG="$WORK/pkg"
LIB="$PKG/usr/lib/healthmonitor"
mkdir -p "$LIB" "$PKG/DEBIAN" "$PKG/usr/bin" "$PKG/usr/share/applications" "$PKG/usr/share/pixmaps"
unzip -q "$ZIP" -d "$LIB"

VERSION="$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["version"])' "$LIB/release.json")"
RID="$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["rid"])' "$LIB/release.json")"
case "$RID" in
  linux-x64) ARCH=amd64 ;;
  linux-arm64) ARCH=arm64 ;;
  *) echo "Not a Linux package: $RID" >&2; exit 1 ;;
esac

# Installed by apt, so apt (not the app) keeps it current: the app reads this and says so instead of trying to replace itself.
python3 - "$LIB/release.json" <<'PY'
import json, sys
p = sys.argv[1]; d = json.load(open(p)); d["managed"] = "apt"; json.dump(d, open(p, "w"))
PY

chmod -R u=rwX,go=rX "$LIB"
find "$PKG" -type d -exec chmod 755 {} +
chmod 755 "$LIB/HealthMonitor.Desktop"
ln -s ../lib/healthmonitor/HealthMonitor.Desktop "$PKG/usr/bin/healthmonitor"
install -m 644 "$ROOT/build/icon.png" "$PKG/usr/share/pixmaps/healthmonitor.png"
cat > "$PKG/usr/share/applications/healthmonitor.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=Health Monitor
Comment=Your health data, kept on your own disk
Exec=healthmonitor
Icon=healthmonitor
Terminal=false
Categories=Utility;Health;
DESKTOP
chmod 644 "$PKG/usr/share/applications/healthmonitor.desktop"

SIZE="$(du -sk "$PKG/usr" | cut -f1)"
cat > "$PKG/DEBIAN/control" <<CONTROL
Package: healthmonitor
Version: $VERSION
Section: utils
Priority: optional
Architecture: $ARCH
Installed-Size: $SIZE
Depends: libx11-6, libice6, libsm6, libfontconfig1
Maintainer: Ashworx Global <noreply@users.noreply.github.com>
Homepage: https://github.com/Ashworx-Global/HealthMonitor
Description: Personal health archive for Garmin watch and Android phone data
 Archives your watch's files into per-day folders on your own disk, with charts,
 a calendar, routes, a journal, goals and badges. Pairs with the Android
 companion app over your home network.
CONTROL

DEB="$OUT/healthmonitor_${VERSION}_${ARCH}.deb"
dpkg-deb --root-owner-group --build "$PKG" "$DEB" >/dev/null
echo "$DEB"
