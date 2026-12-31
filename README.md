# HealthMonitor

Cross-platform desktop archive for a connected Forerunner 55 (Windows, macOS, Linux). The app reads the watch, stages original FIT files, converts them into daily JSON, writes a Markdown summary, and copies everything into your archive folder. An optional Google Drive mirror copies the whole archive to your mounted Drive folder or via the official Drive API. An Android companion app lets you log gym workouts and food/drink on your phone and sync them back into the same archive — see [Phone companion](#phone-companion-android) below.

**New to Health Monitor? Take the [feature tour](docs/FEATURES.md)**, with screenshots of every screen, or jump to [Install](#install).

![HealthMonitor dashboard — calendar, the day's recorded activity and health coverage, and recent-activity comparison](docs/screenshot-dashboard.jpg)

## Install

Download links are on the [Releases page](https://github.com/Ashworx-Global/HealthMonitor/releases/latest). Every release has the desktop app for Linux, Windows and macOS, and the Android companion app. Pick one way to install the desktop app.

### Linux: apt (Debian, Ubuntu, Linux Mint)

Add the signed repository once, then install and update with apt:

```bash
sudo install -d -m 0755 /etc/apt/keyrings
curl -fsSL https://ashworx-global.github.io/HealthMonitor/healthmonitor.asc | sudo tee /etc/apt/keyrings/healthmonitor.asc >/dev/null
echo "deb [signed-by=/etc/apt/keyrings/healthmonitor.asc] https://ashworx-global.github.io/HealthMonitor ./" | sudo tee /etc/apt/sources.list.d/healthmonitor.list
sudo apt update && sudo apt install healthmonitor
```

Start it from your application menu or with `healthmonitor`. To update: `sudo apt update && sudo apt upgrade`. For amd64 and arm64.
To install one file instead: `sudo apt install ./healthmonitor_<version>_amd64.deb` (from the release page).

### macOS

1. Download `HealthMonitor-<version>-osx-universal.dmg` from the release page. It is for both Intel and Apple silicon Macs, macOS 12 or later.
2. Open it and drag **HealthMonitor** onto **Applications**.
3. Open it from Applications. The app is not signed with an Apple developer certificate, so macOS blocks it the first time: open **System Settings, Privacy & Security**, scroll down and click **Open Anyway**. This is only needed once; updates the app installs itself are not blocked.

Open it from Applications, not from the disk image: it cannot update itself there.

If you have an older `osx-x64` or `osx-arm64` zip copy, install from the disk image once and delete the old folder. Your data is kept; it is stored separately.

### Linux and Windows: zip

1. Download `HealthMonitor-<version>-<platform>.zip` for your system from the release page: `linux-x64`, `linux-arm64`, `win-x64` or `win-arm64`.
2. Unzip it into a folder **you can write to** (not `C:\Program Files`), for example `~/Apps/HealthMonitor` or `C:\Users\you\HealthMonitor`. The app updates itself by replacing the files in its own folder.
3. Run `HealthMonitor.Desktop` (`HealthMonitor.Desktop.exe` on Windows).
   - **Windows:** if SmartScreen warns, choose *More info* then *Run anyway*. The app is not code-signed.
   - **Linux:** needs `libx11`, `libice6`, `libsm6` and `libfontconfig1`, which a desktop install already has. Make sure the file is executable (`chmod +x HealthMonitor.Desktop`).

### Updates

Release copies check GitHub when they start and every six hours. A new version is downloaded, checked against its published checksum, swapped in and the app restarts. Your data is stored separately (`~/.local/share/HealthMonitor.Desktop` on Linux, `~/Library/Application Support/HealthMonitor.Desktop` on macOS) and is never touched. Turn automatic installs off, check by hand, or see the version in **Settings, About and updates**; with automatic installs off, a banner offers the update instead. Copies installed with apt are updated by apt, and a copy run from source never updates itself.

### Android companion app

The phone app is bundled in every desktop package, so there is no app store and no extra download:

1. Install it on the phone once. Either open `HealthMonitor-Companion-<version>.apk` from the release page on the phone and allow *install unknown apps* when asked, or plug the phone in with USB debugging on and run `adb install HealthMonitor-Companion-<version>.apk`.
2. In the desktop app open **Settings, Phone companion, Pair a phone**, and enter the code in the phone app.
3. From then on, when the desktop app has a newer phone app than the one installed, the phone shows **App update ready** after a sync. Tap **Download & install**. The update comes from your computer over your own network.

Phone updates only install over an app signed with the same key, so always update through the desktop app or the release APKs, not a build you compiled yourself.

Maintainers: see [RELEASING.md](RELEASING.md) for how a release is built and published.

## First-time setup — where does everything come from?

Open the app → **⚙ Settings**, now organized into tabs (General, AI commentary, Google Drive, Phone companion, Hevy, Nutrition) so every section has room to breathe. The **❓ Setup guide** button in the top bar walks through every step below.

![Setup guide modal — where FIT files come from, watch-unreachable options, archive layout, Google Drive and AI setup](docs/setup-guide.jpg)

### 1. Where the FIT files come from
The watch stores original `.fit` files internally. Plug it in with a USB **data** cable (charging-only cables carry no data). It mounts as an external drive and the app scans it automatically; use **Import watch** to trigger a scan manually. Files are read from `GARMIN/Activity`, `GARMIN/Sleep`, `GARMIN/Monitor`, `GARMIN/Metrics`, `GARMIN/SUMMARY`, `GARMIN/Totals`, `GARMIN/Records`, `GARMIN/HSA`. The app copies FIT files — it never writes to or deletes from the watch.

### 2. Watch unreachable? Get files manually
- Reconnect the watch, unlock it (press the power button), and confirm your computer shows a new drive. Forerunner 55 uses Mass Storage mode.
- Or export activities from Garmin Connect: Activity → gear icon → **Export Original** (`.fit`).
- Or sync via Garmin Express (Windows/Mac).
- Put exported `.fit` files into any folder and set **FIT source folder** in Settings — the next import reads them from there, even with no watch attached.

### 3. Where to put the files
The **archive folder** (Settings → General → Archive folder) is your permanent, organized copy. Every day becomes `GarminData/YYYY/MM/DD/` with `raw/<sha256>-<name>.fit`, `data/day.json`, `manifest.json` and `summary.md`. Any absolute path works — local disk, external drive, or a mounted Google Drive folder.

![Settings → General tab — appearance, archive folder, FIT source folder, timezone](docs/settings-general.jpg)

## Run

```bash
npm install
npm run dev
```

Keep the app running in the tray to import on plug-in, or choose **Launch at login** from the tray menu. Use **Import watch** for a manual scan (falls back to the FIT source folder when no watch is found). Change archive root, FIT source folder, local timezone and optional AI service via **Settings**. The device is discovered by its `GARMIN` directory, not hardcoded.

### Platform watch discovery

- **Windows:** drive letters `A:\`–`Z:\`
- **macOS:** volumes under `/Volumes`
- **Linux:** `/media/<user>`, `/run/media/<user>`, and `/mnt`

### Google Drive backup

Settings → *Google Drive backup* enables a mirror of the archive into your Google Drive. The destination is auto-detected per platform (`G:\My Drive` on Windows, `~/Library/CloudStorage/GoogleDrive-<account>/My Drive` on macOS, `/media/<user>/My Drive` on Linux) or you can type a path yourself. Two modes:

**Mounted Drive (recommended).** Install Google Drive for desktop, sign in, and the app detects the mounted folder. Mirror copies are verified by SHA-256, skip identical files, and never delete anything on either side. Cloud sync is the Drive client's job; the app cannot confirm it. If Drive already holds a `GarminData` archive from another computer, set **Archive folder** to that folder instead of turning the mirror on: a mirror replaces Drive files that differ from the local copy.

**Google Drive API (advanced — not yet functional).** Direct upload via the official Drive API is planned but **not implemented yet**. The settings are stored for when it lands. Plain API keys (`AIza...`) cannot upload to Drive — when implemented, it will use an OAuth 2.0 desktop client:

1. Open [console.cloud.google.com](https://console.cloud.google.com) and create a project.
2. **APIs & Services → Library → Google Drive API → Enable**.
3. **APIs & Services → Credentials → Create Credentials → OAuth client ID → Application type: Desktop app** → name it → Create.
4. Copy the **Client ID** (ends in `.apps.googleusercontent.com`) and enter it in Settings.
5. The **Client Secret** stays on your machine only — set it as an environment variable (e.g. `GDRIVE_SECRET`), then enter just the variable's name in Settings. Restart the app after setting it.

For now, use **Mounted Drive**, which is fully functional. Both modes are verified by SHA-256 and never delete anything.

## Hevy gym log

HealthMonitor can back up gym workouts logged in the [Hevy](https://www.hevyapp.com/) app and show them beside your watch data. Settings → *Hevy gym log* has two independent routes — use either or both:

**Hevy API (Hevy Pro account).** Hevy's public API ([developers.hevy.com](https://developers.hevy.com/)) requires a Pro subscription. In the Hevy app go to **Settings → Developer → API Key**, then:

1. Put the key in an environment variable, never in the app (e.g. `export HEVY_API_KEY="..."` on Linux/macOS, or *Edit environment variables for your account* on Windows). Restart HealthMonitor afterwards.
2. In Settings, enter the variable's **name** (e.g. `HEVY_API_KEY`), not the key.
3. Press **Sync now**. The first sync pulls every workout (paginated, 10 at a time per Hevy's limit); later syncs ask only for what changed since the last sync via Hevy's `/workouts/events` endpoint, including deletions.

**Hevy CSV export (any account, including free).** In the Hevy app: **Settings → Export & Import data → Export workouts**. Either:
- Pick the exported file once with **Import CSV…**, or
- Set a **CSV export folder** in Settings and drop exports there; HealthMonitor watches it (checked roughly once a minute) and imports new or changed files automatically, and also scans it on **Sync now**.

Both routes archive the raw payload (the JSON Hevy returned, or the matching CSV rows) immutably under that day's `raw/` folder, verified by SHA-256 like FIT files, and are included in the Google Drive mirror. A Hevy workout that overlaps a watch-recorded session (by at least half the shorter one's duration, or 10 minutes) is shown as one activity — heart rate from the watch, exercises and sets from Hevy — instead of two. A workout with no matching watch session becomes its own "strength" activity. Editing or deleting a workout in Hevy (API route only) updates or removes it on the next sync; CSV exports have no IDs, so re-importing the same file does not duplicate workouts but cannot detect a deletion from Hevy's side.

**What Hevy does not provide:** no GPS or heart-rate data from the workout itself (Hevy does not record either) — the watch is still the heart-rate source for a matched session. The CSV export has no stable workout ID or `updated_at`, so CSV-only syncing cannot tell an edit from a new workout with the same title and time; it is deduplicated by title + start + end time instead. Body-weight sets with no logged weight contribute reps but not volume.

## Phone companion (Android)

An Android app (`android/`, package `app.healthmonitor.companion`) lets you log gym workouts and food/drink from your phone — no Google Play listing involved. It talks to this desktop app directly over your local network; nothing goes through the internet.

![Settings → Phone companion tab — pairing, wireless and USB app updates](docs/settings-phone-companion.jpg)

**Pairing.** Settings → *Phone companion* → enable *"Let paired phones send workouts to this computer"* → **Pair a phone**. Enter the 6-digit code shown into the phone app within its countdown. The phone finds the computer by broadcasting on the local network (UDP discovery); if that's blocked by your router or a VPN, the phone's pairing screen also accepts the computer's address typed in directly (shown in Settings → Phone companion, or in the desktop titlebar).

**Gym workouts.** Log sets, reps and weight on the phone mid-workout; finished workouts sync to this computer next time the phone is reachable, and are archived and matched against watch data exactly like a Hevy workout (see above).

**Food & drink.** The phone's **Food** tab quick-logs drinks and meals against presets and repeatable combos you define in Settings → *Nutrition* (e.g. "Water" with Glass/Tin sizes, or a "Breakfast" combo of oats + banana + coffee). Entries sync back and are archived alongside the day's other data.

![Settings → Nutrition tab — quick-add presets and meal combos for the phone's Food tab](docs/settings-nutrition.jpg)

<table><tr>
<td><img src="docs/phone-training-tab.jpg" alt="Phone app — Training tab showing a workout in progress and recent sessions" width="280"></td>
<td><img src="docs/phone-food-tab.jpg" alt="Phone app — Food tab with quick-add drink and meal presets" width="280"></td>
</tr></table>

**Keeping the phone's app up to date.** `npm run build` builds a signed APK (`android/app/build/outputs/apk/{debug,release}/app-*.apk`) alongside the desktop app, versioned from git (`versionCode` = commit count, so Android always accepts the update; `versionName` includes the short commit SHA). Settings → Phone companion auto-detects this built APK — no path to set unless you keep it somewhere else. Two ways to install it on a phone:
- **Wireless:** **Push update to paired phones** — each paired phone fetches and installs it the next time it syncs, no cable needed.
- **USB:** connect the phone with a USB **data** cable and enable USB debugging, then **Push update via USB** (uses `adb`; install Android platform-tools or set `ANDROID_HOME` if it isn't found).

## Archive structure

Each `GarminData/YYYY/MM/DD/` includes `raw/<sha256>-<original>.fit` (or `-hevy-<id>.json` / `-hevy-<id>.csv` for Hevy payloads), `data/day.json`, `manifest.json`, and `summary.md`. JSON schema version 1 contains `activities`, `health`, `coverage`, and `sources`; each source and activity carries a `kind`/`source` field so Hevy entries (`hevy-api`, `hevy-csv`) are distinguishable from Garmin FIT ones. A top-level `hevy-sync.json` in the archive root tracks the API sync cursor and which day each Hevy workout is filed under; it is managed by the app, not by hand. Source FIT files may be copied into more than one day for an overnight activity. Original FIT data is authoritative; unknown FIT message names and unsupported coverage are recorded without invented values. The summary has a managed region; text outside its markers survives regeneration. The parser can identify some sparse Garmin sleep-level events, but cannot verify total sleep duration from them. Missing metrics are not zeros.

Decoded daily health metrics: steps (running totals per activity type, summed from each type's daily peak), all-day heart rate, resting heart rate, stress, respiration, and moderate/vigorous intensity minutes (vigorous counted double, Garmin's convention). Monitor readings stored with Garmin's compressed 16-bit timestamps are resolved against the preceding full timestamp. Re-importing an already archived day backfills newly supported metrics.

GPS routes: activities recorded with GPS (outdoor rides, runs, walks, open-water swims) get a route file at `data/tracks/<sha256>-<session>.json` beside the day, drawn on a map in the daily journal. Pool swims and indoor sessions have no GPS and no map. **Re-process archive** (or `npx tsx scripts/reprocess-archive.ts`) creates routes for activities archived before this feature. The optional background map loads tiles from OpenStreetMap, which reveals the area being viewed; untick *Background map* to draw the route offline. Routes are never sent to the AI service.

Focus areas: the route map highlights up to six stretches to work on (climbs, high effort at low speed, lost pace, the hardest effort and the longest stop), each with a fly-out box giving its figures and a suggestion. Click a box to zoom to its stretch. They are worked out on your computer by comparing each stretch with the rest of the same activity, so they are not comparable between rides, and GPS cannot tell wind, surface or traffic from fatigue. Untick *Focus areas* to hide them. White arrows beside the route show which way you were going; they keep to the left of travel, so an out-and-back road shows both directions.

**Drive limitation:** a successful write to a mounted Drive folder does not prove Google's client uploaded it. Check Google Drive for desktop's sync status yourself. If the mount is absent, the app retains staged files locally and marks them pending. It never deletes source watch files or archived originals. Avoid storing the project repository or staging directory inside the cloud folder; only `GarminData` is the archive.

## AI and analysis

AI is optional. Any HTTPS **OpenAI-compatible chat-completions** endpoint works: OpenRouter, OpenAI, Groq, or a local server behind HTTPS.

1. Put your API key in an environment variable, never in the app. For example, on Linux/macOS add `export OPENROUTER_API_KEY="sk-or-..."` to `~/.profile` and log out and back in. On Windows use *Edit environment variables for your account*. Restart HealthMonitor afterwards.
2. In **⚙ Settings**, fill in:
   - **AI endpoint:** e.g. `https://openrouter.ai/api/v1/chat/completions`
   - **AI model:** e.g. `openai/gpt-4o-mini` or an `anthropic/claude-…` model on OpenRouter
   - **API key environment variable name:** e.g. `OPENROUTER_API_KEY`
3. Commentary is written automatically for newly imported days. For any existing day, select it and press **✦ Generate AI insights**.

### Claude Desktop

You can also use [Claude Desktop](https://claude.ai/download), with or without the endpoint above. It needs no API key.

1. In **⚙ Settings → AI commentary**, press **Add to Claude Desktop**. HealthMonitor builds an extension for this computer and opens it.
2. Confirm the install in Claude Desktop. If nothing opens, install the file shown in Settings from Claude Desktop's **Settings → Extensions**.
3. Ask Claude something like *"Compare my last two weeks in HealthMonitor"* or *"Write commentary for yesterday and save it to HealthMonitor"*.

Claude can list archived days, read the same daily aggregates described below, and save commentary to a day (replacing that day's AI commentary) under the same rules. What it reads is sent to Anthropic as part of your chat. HealthMonitor does not need to be running. Automatic commentary on import and **✦ Generate AI insights** still use the endpoint, because other apps cannot call Claude Desktop. After updating HealthMonitor, press the button again to update the extension.

### What is sent

If something is wrong, the app says why: a missing key variable, an HTTP error from the provider (with its message), a timeout, or a reply that was discarded. Only daily aggregates (steps, heart rate, stress, intensity minutes, activity totals) and availability flags are sent. No FIT data, GPS, device serial, source paths or API key leaves your machine. AI commentary must avoid numbers and cite only dates present in your data, otherwise it is discarded; it is marked as AI-written and is not medical advice. Refreshing a day's facts keeps its existing commentary. Factual Markdown works without AI.

Open this repository in OpenCode and ask for the `garmin-insights` skill, or ask the `garmin-analyst` subagent to summarize chosen days or draft gap-aware graph specifications. Its output is read-only; the app manages on-disk summaries.

## Tests

`npm test` · `npm run typecheck` · `npm run build`. Synthetic FIT fixtures are generated in tests; tests do not write to the actual watch or Drive.

## Packaging

```bash
npm run dist:win   # Windows portable
npm run dist:mac   # macOS .dmg
npm run dist:linux # Linux AppImage
```