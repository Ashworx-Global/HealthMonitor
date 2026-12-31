#!/usr/bin/env bash
# Builds the Mac app, for Intel and Apple silicon in one: HealthMonitor-<version>-osx-universal.dmg (what people install) and
# HealthMonitor-<version>-osx-universal.zip (what the app downloads to update itself). Needs a Mac with the command line tools.
#
#   scripts/package-mac.sh <output-folder> [companion.apk]
#
# .NET has no universal build, so the app carries one program folder per processor, in Contents/Resources/x64 and arm64.
# The program macOS starts, Contents/MacOS/HealthMonitor, is universal, and each half of it runs its own folder.
#
# Signed "ad hoc" unless MACOS_SIGN_IDENTITY names a Developer ID certificate.
set -euo pipefail

OUT="${1:?usage: package-mac.sh <output-folder> [companion.apk]}"
APK="${2:-}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
VERSION="${HM_VERSION:-$(tr -d '[:space:]' < "$ROOT/VERSION")}"
IDENTITY="${MACOS_SIGN_IDENTITY:--}"
NAME="HealthMonitor-$VERSION-osx-universal"

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$OUT"
OUT="$(cd "$OUT" && pwd)"
APP="$STAGE/image/HealthMonitor.app"
RES="$APP/Contents/Resources"
mkdir -p "$APP/Contents/MacOS" "$RES"

for arch in x64 arm64; do
  # HM_PUBLISH_ARGS is for scripts/test-mac-update.sh.
  # shellcheck disable=SC2086
  dotnet publish "$ROOT/dotnet/HealthMonitor.Desktop/HealthMonitor.Desktop.csproj" -c Release -r "osx-$arch" --self-contained true \
    -p:Version="$VERSION" -p:DebugType=None -p:DebugSymbols=false -o "$RES/$arch" --nologo -v q -clp:ErrorsOnly ${HM_PUBLISH_ARGS:-}
  # The starter .NET makes holds the path of the program to run, with room to spare. Point it at this processor's folder.
  python3 - "$RES/$arch/HealthMonitor.Desktop" "$STAGE/start-$arch" "../Resources/$arch/HealthMonitor.Desktop.dll" <<'PY'
import sys
source, target, path = sys.argv[1:]
data = open(source, "rb").read()
old = b"HealthMonitor.Desktop.dll" + b"\0" * 200
if data.count(old) < 1 or data.count(b"HealthMonitor.Desktop.dll") != 1:
    sys.exit("The .NET starter is not laid out as expected, so it cannot be pointed at its program folder.")
new = path.encode()
at = data.index(old)
open(target, "wb").write(data[:at] + new + b"\0" * (len(old) - len(new)) + data[at + len(old):])
PY
  rm "$RES/$arch/HealthMonitor.Desktop"
done
lipo -create "$STAGE/start-x64" "$STAGE/start-arm64" -output "$APP/Contents/MacOS/HealthMonitor"
chmod 755 "$APP/Contents/MacOS/HealthMonitor"

# Tells the running app what it is, so it knows which package to fetch when it updates.
printf '{"version":"%s","rid":"osx-universal","exe":"Contents/MacOS/HealthMonitor"}\n' "$VERSION" > "$RES/release.json"

if [[ -n "$APK" ]]; then
  META="$(dirname "$APK")/output-metadata.json"
  [[ -f "$META" ]] || { echo "No output-metadata.json beside $APK, so the phone app's version is unknown." >&2; exit 1; }
  mkdir -p "$RES/companion"
  cp "$APK" "$RES/companion/HealthMonitor-Companion.apk"
  python3 - "$META" "$RES/companion/companion.json" <<'PY'
import json, sys
element = json.load(open(sys.argv[1]))["elements"][0]
json.dump({"versionCode": element["versionCode"], "versionName": element["versionName"]}, open(sys.argv[2], "w"))
PY
fi

ICONS="$STAGE/icon.iconset"; mkdir "$ICONS"
for size in 16 32 128 256 512; do
  sips -z $size $size "$ROOT/build/icon.png" --out "$ICONS/icon_${size}x${size}.png" >/dev/null
  sips -z $((size * 2)) $((size * 2)) "$ROOT/build/icon.png" --out "$ICONS/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$ICONS" -o "$RES/icon.icns"

# The oldest macOS this version of .NET runs on, read from .NET itself.
MINIMUM="$(vtool -show-build "$RES/arm64/libcoreclr.dylib" | awk '/minos/ {print $2; exit}')"
cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>app.healthmonitor.desktop</string>
  <key>CFBundleName</key><string>Health Monitor</string>
  <key>CFBundleDisplayName</key><string>Health Monitor</string>
  <key>CFBundleExecutable</key><string>HealthMonitor</string>
  <key>CFBundleIconFile</key><string>icon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>LSMinimumSystemVersion</key><string>${MINIMUM:?could not read the oldest supported macOS}</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.healthcare-fitness</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSLocalNetworkUsageDescription</key><string>Your phone finds this computer and sends workouts, food and sleep over your own network.</string>
  <key>NSRemovableVolumesUsageDescription</key><string>Reads activity files from a Garmin watch that is plugged in.</string>
  <key>NSFileProviderDomainUsageDescription</key><string>Imports your GarminData archive from Google Drive. It is only read.</string>
  <key>NSDocumentsFolderUsageDescription</key><string>Opens files you choose and exports your journal.</string>
  <key>NSDownloadsFolderUsageDescription</key><string>Opens files you choose to import.</string>
  <key>NSDesktopFolderUsageDescription</key><string>Opens files you choose to import.</string>
</dict>
</plist>
PLIST
plutil -lint -s "$APP/Contents/Info.plist"

# Apple silicon only runs signed code: the libraries first, then the app that seals them.
SIGN=(codesign --force --sign "$IDENTITY")
if [[ "$IDENTITY" == - ]]; then SIGN+=(--timestamp=none); else SIGN+=(--timestamp); fi
xattr -cr "$APP"
# Some of .NET's libraries carry a signature codesign will not replace ("timestamps differ"), so take the old ones off first.
find "$RES/x64" "$RES/arm64" -type f \( -name '*.dylib' -o -name createdump \) -print0 | while IFS= read -r -d '' file; do
  codesign --remove-signature "$file"
  "${SIGN[@]}" "$file"
done
"${SIGN[@]}" "$APP"
codesign --verify --deep --strict "$APP"

rm -f "$OUT/$NAME.zip" "$OUT/$NAME.dmg"
ditto -c -k --norsrc --keepParent "$APP" "$OUT/$NAME.zip"
ln -s /Applications "$STAGE/image/Applications"
hdiutil create -quiet -volname "Health Monitor" -srcfolder "$STAGE/image" -fs HFS+ -format ULMO "$OUT/$NAME.dmg"
echo "$OUT/$NAME.dmg"
echo "$OUT/$NAME.zip"
