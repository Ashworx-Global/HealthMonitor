#!/usr/bin/env bash
# Checks that the Mac app really updates itself: installs an old copy from its disk image, opens it the way Finder does, and
# waits for it to find a newer version on a local test server, swap itself and open again. Needs a logged-in Mac.
# The copies it builds keep their data in a temporary home folder, so your own data is not used.
#
#   scripts/test-mac-update.sh [folder to install into, default a temporary one; /Applications is the real thing]
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WORK="$(cd "$(mktemp -d)" && pwd -P)"
INTO="${1:-$WORK/Applications}"
APP="$INTO/HealthMonitor Update Test.app"
PORT=47399
SERVER=""
[[ ! -e "$APP" ]] || { echo "$APP already exists." >&2; exit 1; }
running() { pgrep -f "$APP/Contents/MacOS/HealthMonitor" || true; }
cleanup() {
  for p in $(running) $SERVER; do kill "$p" 2>/dev/null || true; done
  hdiutil detach -quiet "$WORK/mount" 2>/dev/null || true
  rm -rf "$APP" "$WORK"
}
trap cleanup EXIT
fail() { echo "FAIL $1" >&2; echo "--- server log" >&2; cat "$WORK/server.log" >&2 || true; exit 1; }

echo "Building…"
HM_PUBLISH_ARGS="-p:DefineConstants=UPDATE_TEST" HM_VERSION=0.0.2 "$ROOT/scripts/package-mac.sh" "$WORK/built" >"$WORK/build.log" 2>&1 || { tail -20 "$WORK/build.log" >&2; exit 1; }
mkdir -p "$WORK/home/Library/Application Support" "$WORK/new" "$WORK/old" "$WORK/mount" "$INTO"
ditto -x -k "$WORK/built/HealthMonitor-0.0.2-osx-universal.zip" "$WORK/new"
PLIST="$WORK/new/HealthMonitor.app/Contents/Info.plist"
/usr/libexec/PlistBuddy -c "Add :LSEnvironment dict" -c "Add :LSEnvironment:CFFIXED_USER_HOME string $WORK/home" -c "Add :LSEnvironment:HM_UPDATE_API string http://127.0.0.1:$PORT" \
  -c "Set :CFBundleIdentifier app.healthmonitor.updatetest" "$PLIST"
ditto "$WORK/new" "$WORK/old"
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString 0.0.1" -c "Set :CFBundleVersion 0.0.1" "$WORK/old/HealthMonitor.app/Contents/Info.plist"
sed -i '' 's/"version":"0.0.2"/"version":"0.0.1"/' "$WORK/old/HealthMonitor.app/Contents/Resources/release.json"
for v in old new; do codesign --force --sign - --timestamp=none "$WORK/$v/HealthMonitor.app" 2>/dev/null; done

# The test build checks for this file and refuses to start without it, so it cannot open your real data.
touch "$WORK/home/Library/Application Support/hm-test-home"

SITE="$WORK/site"; LATEST="$SITE/repos/Ashworx-Global/HealthMonitor/releases"; mkdir -p "$LATEST"
ZIP=HealthMonitor-0.0.2-osx-universal.zip
ditto -c -k --norsrc --keepParent "$WORK/new/HealthMonitor.app" "$SITE/$ZIP"
(cd "$SITE" && shasum -a 256 "$ZIP" > SHA256SUMS.txt)
cat > "$LATEST/latest" <<JSON
{"tag_name":"v0.0.2","assets":[
 {"name":"$ZIP","browser_download_url":"http://127.0.0.1:$PORT/$ZIP","size":1},
 {"name":"SHA256SUMS.txt","browser_download_url":"http://127.0.0.1:$PORT/SHA256SUMS.txt","size":1}]}
JSON
python3 -m http.server "$PORT" --bind 127.0.0.1 --directory "$SITE" >"$WORK/server.log" 2>&1 & SERVER=$!

hdiutil create -quiet -volname "HM test" -srcfolder "$WORK/old" -fs HFS+ "$WORK/old.dmg"
hdiutil attach -quiet -nobrowse -readonly -mountpoint "$WORK/mount" "$WORK/old.dmg"
ditto "$WORK/mount/HealthMonitor.app" "$APP"
hdiutil detach -quiet "$WORK/mount"

echo "Opening version 0.0.1…"
open "$APP"
version() { plutil -extract CFBundleShortVersionString raw "$APP/Contents/Info.plist" 2>/dev/null || true; }
first=""
for _ in $(seq 30); do first="$(running)"; [[ -n "$first" ]] && break; sleep 0.5; done
sleep 2
[[ -n "$first" && -n "$(running)" ]] || fail "the app did not start"
for _ in $(seq 120); do [[ "$(version)" == 0.0.2 ]] && break; sleep 1; done
[[ "$(version)" == 0.0.2 ]] || fail "the app did not replace itself (still $(version))"
echo "ok   the app replaced itself with 0.0.2"
second=""
for _ in $(seq 20); do second="$(running)"; [[ -n "$second" && "$second" != "$first" ]] && break; sleep 1; done
[[ -n "$second" && "$second" != "$first" ]] || fail "the new version did not open"
# A slow machine can take most of a minute to open the app. Its check for updates shows that it is up; then see that it settles.
checks() { grep -c 'releases/latest' "$WORK/server.log" || true; }
for _ in $(seq 90); do [[ "$(checks)" -ge 2 ]] && break; sleep 1; done
sleep 6
[[ "$(running)" == "$second" ]] || fail "the new version did not stay open"
echo "ok   the new version opened and stayed open"
[[ "$(grep -c "GET /$ZIP" "$WORK/server.log")" == 1 ]] || fail "it downloaded the update more than once"
[[ "$(checks)" == 2 ]] || fail "the new version did not check for updates once"
echo "ok   it checked again and did not update twice"
codesign --verify --deep --strict "$APP" || fail "the updated app's signature is broken"
echo "ok   the updated app's signature is intact"
[[ -z "$(find "$INTO" -maxdepth 1 -name '.healthmonitor-*')" ]] || fail "leftovers beside the app"
[[ -f "$WORK/home/Library/Application Support/HealthMonitor.Desktop/update-settings.json" ]] || fail "it did not use the test's home folder"
echo "ok   nothing left behind"
echo "Mac update test passed."
