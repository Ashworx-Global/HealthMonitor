# GarminData

Cross-platform desktop archive for a connected Forerunner 55 (Windows, macOS, Linux). The app reads the watch, stages original FIT files, converts them into daily JSON, writes a Markdown summary, and copies everything into your archive folder. An optional Google Drive mirror copies the whole archive to your mounted Drive folder or via the official Drive API.

![GarminData dashboard — overview with archive stats, activity and stress trends, and the day-by-day journal (sample data shown)](docs/screenshot-dashboard.jpg)

*Screenshot shows the app running with synthetic sample data.*

## First-time setup — where does everything come from?

Open the app → **⚙ Settings**. The **❓ Setup guide** button in the top bar walks through every step below.

![Setup guide modal — where FIT files come from, watch-unreachable options, archive layout, Google Drive and AI setup](docs/setup-guide.jpg)

*Setup guide with synthetic sample data.*

### 1. Where the FIT files come from
The watch stores original `.fit` files internally. Plug it in with a USB **data** cable (charging-only cables carry no data). It mounts as an external drive and the app scans it automatically; use **Import watch** to trigger a scan manually. Files are read from `GARMIN/Activity`, `GARMIN/Sleep`, `GARMIN/Monitor`, `GARMIN/Metrics`, `GARMIN/SUMMARY`, `GARMIN/Totals`, `GARMIN/Records`, `GARMIN/HSA`. The app copies FIT files — it never writes to or deletes from the watch.

### 2. Watch unreachable? Get files manually
- Reconnect the watch, unlock it (press the power button), and confirm your computer shows a new drive. Forerunner 55 uses Mass Storage mode.
- Or export activities from Garmin Connect: Activity → gear icon → **Export Original** (`.fit`).
- Or sync via Garmin Express (Windows/Mac).
- Put exported `.fit` files into any folder and set **FIT source folder** in Settings — the next import reads them from there, even with no watch attached.

### 3. Where to put the files
The **archive folder** (Settings → Archive folder) is your permanent, organized copy. Every day becomes `GarminData/YYYY/MM/DD/` with `raw/<sha256>-<name>.fit`, `data/day.json`, `manifest.json` and `summary.md`. Any absolute path works — local disk, external drive, or a mounted Google Drive folder.

![Archive settings dialog — archive folder, FIT source folder, AI settings and Google Drive backup](docs/settings-dialog.jpg)

*Archive settings with synthetic sample data.*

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

Settings → *Google Drive backup* enables a mirror of the archive into your Google Drive. The destination is auto-detected per platform (`G:\My Drive` on Windows, `/Volumes/My Drive` on macOS, `/media/<user>/My Drive` on Linux) or you can type a path yourself. Two modes:

**Mounted Drive (recommended).** Install Google Drive for desktop, sign in, and the app detects the mounted folder. Mirror copies are verified by SHA-256, skip identical files, and never delete anything on either side. Cloud sync is the Drive client's job; the app cannot confirm it.

**Google Drive API (advanced — not yet functional).** Direct upload via the official Drive API is planned but **not implemented yet**. The settings are stored for when it lands. Plain API keys (`AIza...`) cannot upload to Drive — when implemented, it will use an OAuth 2.0 desktop client:

1. Open [console.cloud.google.com](https://console.cloud.google.com) and create a project.
2. **APIs & Services → Library → Google Drive API → Enable**.
3. **APIs & Services → Credentials → Create Credentials → OAuth client ID → Application type: Desktop app** → name it → Create.
4. Copy the **Client ID** (ends in `.apps.googleusercontent.com`) and enter it in Settings.
5. The **Client Secret** stays on your machine only — set it as an environment variable (e.g. `GDRIVE_SECRET`), then enter just the variable's name in Settings. Restart the app after setting it.

For now, use **Mounted Drive**, which is fully functional. Both modes are verified by SHA-256 and never delete anything.

## Hevy gym log

GarminData can back up gym workouts logged in the [Hevy](https://www.hevyapp.com/) app and show them beside your watch data. Settings → *Hevy gym log* has two independent routes — use either or both:

**Hevy API (Hevy Pro account).** Hevy's public API ([developers.hevy.com](https://developers.hevy.com/)) requires a Pro subscription. In the Hevy app go to **Settings → Developer → API Key**, then:

1. Put the key in an environment variable, never in the app (e.g. `export HEVY_API_KEY="..."` on Linux/macOS, or *Edit environment variables for your account* on Windows). Restart GarminData afterwards.
2. In Settings, enter the variable's **name** (e.g. `HEVY_API_KEY`), not the key.
3. Press **Sync now**. The first sync pulls every workout (paginated, 10 at a time per Hevy's limit); later syncs ask only for what changed since the last sync via Hevy's `/workouts/events` endpoint, including deletions.

**Hevy CSV export (any account, including free).** In the Hevy app: **Settings → Export & Import data → Export workouts**. Either:
- Pick the exported file once with **Import CSV…**, or
- Set a **CSV export folder** in Settings and drop exports there; GarminData watches it (checked roughly once a minute) and imports new or changed files automatically, and also scans it on **Sync now**.

Both routes archive the raw payload (the JSON Hevy returned, or the matching CSV rows) immutably under that day's `raw/` folder, verified by SHA-256 like FIT files, and are included in the Google Drive mirror. A Hevy workout that overlaps a watch-recorded session (by at least half the shorter one's duration, or 10 minutes) is shown as one activity — heart rate from the watch, exercises and sets from Hevy — instead of two. A workout with no matching watch session becomes its own "strength" activity. Editing or deleting a workout in Hevy (API route only) updates or removes it on the next sync; CSV exports have no IDs, so re-importing the same file does not duplicate workouts but cannot detect a deletion from Hevy's side.

**What Hevy does not provide:** no GPS or heart-rate data from the workout itself (Hevy does not record either) — the watch is still the heart-rate source for a matched session. The CSV export has no stable workout ID or `updated_at`, so CSV-only syncing cannot tell an edit from a new workout with the same title and time; it is deduplicated by title + start + end time instead. Body-weight sets with no logged weight contribute reps but not volume.

## Archive structure

Each `GarminData/YYYY/MM/DD/` includes `raw/<sha256>-<original>.fit` (or `-hevy-<id>.json` / `-hevy-<id>.csv` for Hevy payloads), `data/day.json`, `manifest.json`, and `summary.md`. JSON schema version 1 contains `activities`, `health`, `coverage`, and `sources`; each source and activity carries a `kind`/`source` field so Hevy entries (`hevy-api`, `hevy-csv`) are distinguishable from Garmin FIT ones. A top-level `hevy-sync.json` in the archive root tracks the API sync cursor and which day each Hevy workout is filed under; it is managed by the app, not by hand. Source FIT files may be copied into more than one day for an overnight activity. Original FIT data is authoritative; unknown FIT message names and unsupported coverage are recorded without invented values. The summary has a managed region; text outside its markers survives regeneration. The parser can identify some sparse Garmin sleep-level events, but cannot verify total sleep duration from them. Missing metrics are not zeros.

Decoded daily health metrics: steps (running totals per activity type, summed from each type's daily peak), all-day heart rate, resting heart rate, stress, respiration, and moderate/vigorous intensity minutes (vigorous counted double, Garmin's convention). Monitor readings stored with Garmin's compressed 16-bit timestamps are resolved against the preceding full timestamp. Re-importing an already archived day backfills newly supported metrics.

GPS routes: activities recorded with GPS (outdoor rides, runs, walks, open-water swims) get a route file at `data/tracks/<sha256>-<session>.json` beside the day, drawn on a map in the daily journal. Pool swims and indoor sessions have no GPS and no map. **Re-process archive** (or `npx tsx scripts/reprocess-archive.ts`) creates routes for activities archived before this feature. The optional background map loads tiles from OpenStreetMap, which reveals the area being viewed; untick *Background map* to draw the route offline. Routes are never sent to the AI service.

**Drive limitation:** a successful write to a mounted Drive folder does not prove Google's client uploaded it. Check Google Drive for desktop's sync status yourself. If the mount is absent, the app retains staged files locally and marks them pending. It never deletes source watch files or archived originals. Avoid storing the project repository or staging directory inside the cloud folder; only `GarminData` is the archive.

## AI and analysis

AI is optional. Any HTTPS **OpenAI-compatible chat-completions** endpoint works: OpenRouter, OpenAI, Groq, or a local server behind HTTPS.

1. Put your API key in an environment variable, never in the app. For example, on Linux/macOS add `export OPENROUTER_API_KEY="sk-or-..."` to `~/.profile` and log out and back in. On Windows use *Edit environment variables for your account*. Restart GarminData afterwards.
2. In **⚙ Settings**, fill in:
   - **AI endpoint:** e.g. `https://openrouter.ai/api/v1/chat/completions`
   - **AI model:** e.g. `openai/gpt-4o-mini` or an `anthropic/claude-…` model on OpenRouter
   - **API key environment variable name:** e.g. `OPENROUTER_API_KEY`
3. Commentary is written automatically for newly imported days. For any existing day, select it and press **✦ Generate AI insights**.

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