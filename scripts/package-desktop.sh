#!/usr/bin/env bash
# Builds one desktop package: HealthMonitor-<version>-<rid>.zip, a self-contained copy of the app with its release.json and,
# when an APK is given, the Android companion app bundled for pushing to paired phones.
#
#   scripts/package-desktop.sh <rid> <output-folder> [companion.apk]
#
# rid: linux-x64, linux-arm64, win-x64 or win-arm64 (the Mac app is made by package-mac.sh). Run by the release workflow; also fine to run by hand.
set -euo pipefail

RID="${1:?usage: package-desktop.sh <rid> <output-folder> [companion.apk]}"
OUT="${2:?usage: package-desktop.sh <rid> <output-folder> [companion.apk]}"
APK="${3:-}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
VERSION="$(tr -d '[:space:]' < "$ROOT/VERSION")"
EXE="HealthMonitor.Desktop"; [[ "$RID" == win-* ]] && EXE="HealthMonitor.Desktop.exe"

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$OUT"
OUT="$(cd "$OUT" && pwd)"

dotnet publish "$ROOT/dotnet/HealthMonitor.Desktop/HealthMonitor.Desktop.csproj" \
  -c Release -r "$RID" --self-contained true -p:DebugType=None -p:DebugSymbols=false -o "$STAGE" --nologo -v q

# Tells the running app what it is, so it knows which package to fetch when it updates. A developer build has no such file and never updates itself.
printf '{"version":"%s","rid":"%s","exe":"%s"}\n' "$VERSION" "$RID" "$EXE" > "$STAGE/release.json"

if [[ -n "$APK" ]]; then
  META="$(dirname "$APK")/output-metadata.json"
  [[ -f "$META" ]] || { echo "No output-metadata.json beside $APK, so the phone app's version is unknown." >&2; exit 1; }
  mkdir -p "$STAGE/companion"
  cp "$APK" "$STAGE/companion/HealthMonitor-Companion.apk"
  python3 - "$META" "$STAGE/companion/companion.json" <<'PY'
import json, sys
element = json.load(open(sys.argv[1]))["elements"][0]
json.dump({"versionCode": element["versionCode"], "versionName": element["versionName"]}, open(sys.argv[2], "w"))
PY
fi

ZIP="$OUT/HealthMonitor-$VERSION-$RID.zip"
rm -f "$ZIP"
if command -v zip >/dev/null 2>&1; then
  (cd "$STAGE" && zip -r -q -X "$ZIP" .)
else
  python3 - "$STAGE" "$ZIP" <<'PY'
import os, sys, zipfile
stage, out = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for folder, _, files in os.walk(stage):
        for name in files:
            path = os.path.join(folder, name)
            z.write(path, os.path.relpath(path, stage))  # keeps the executable bit
PY
fi
echo "$ZIP"
