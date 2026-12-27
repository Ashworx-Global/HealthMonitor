# HealthMonitor — .NET rewrite proof of concept

An exploration of whether this app's local-first architecture — a FIT-import archive of one
JSON file per day, plus an Android phone companion that syncs workouts over the LAN — still
holds up rewritten in .NET 10. **This is a PoC, not a migration**: it proves the core loop
works end to end, not full feature parity with the Electron app in the rest of this repo
(which this PoC does not touch).

Two separate UI projects sit on top of the same `HealthMonitor.Core`: `HealthMonitor.Maui`
(Android now, iOS later) and `HealthMonitor.Desktop` (Avalonia, for Windows/Linux/macOS desktop
— added after finding that .NET MAUI itself has no Linux desktop target; see the comparison
below).

## Projects

- **`HealthMonitor.Core`** — plain .NET 10 class library, no UI dependencies.
  - `DayData.cs` — the day's domain model (`Activity`, `HealthMetric`, `CompanionEntry`, `SourceRef`).
  - `ArchiveStore.cs` — the local-first archive: `<archiveRoot>/yyyy/MM/dd/data/day.json`, same
    layout as the existing TypeScript app's `src/main/archive/`. Load/save/list/merge.
  - `FitImporter.cs` — decodes a Garmin `.fit` file using Garmin's own official FIT SDK
    (NuGet `Garmin.FIT.Sdk`), mapping session + monitoring messages onto the domain model.
    Equivalent to `src/main/fit/decode.ts`: sessions, GPS, daily monitoring, stress, breathing,
    resting heart rate and sleep levels.
  - `WatchImporter.cs` — finds a Garmin watch mounted as a drive, backs up each FIT file by SHA-256
    under its day's `raw/` folder, converts it into `day.json`, then refreshes `summary.md`
    (`DaySummary.cs`) with optional AI commentary (`DayInsights.cs`). Equivalent to
    `src/main/import/importer.ts` + `src/main/summary/`. The AI service, key variable and time zone
    come from the main app's settings; only daily totals are sent, and only the newest seven days
    of an import get commentary.
  - `SampleFitGenerator.cs` — writes a tiny synthetic `.fit` file with the FIT SDK's encoder,
    so the import flow can be exercised without a real Garmin device or Connect export.
  - `CompanionServer.cs` — minimal local HTTP receiver for the phone companion app
    (`POST /v1/sync`), equivalent to `src/main/companion/server.ts`. No pairing/auth in this
    PoC (the original has a 6-digit pairing code + per-device bearer tokens — worth adding if
    this PoC becomes a real migration).
- **`HealthMonitor.Maui`** — the Android (and future iOS) UI shell. `DayListPage` lists
  archived days and has an "Import sample FIT file" button; `DayDetailPage` shows a day's
  activities, health readings, and companion-app entries. Starts `CompanionServer` on
  `OnAppearing` and shows the address phones should sync to.
- **`HealthMonitor.Desktop`** — the Avalonia desktop UI shell (Windows/Linux/macOS), added to
  compare against MAUI on the one platform (Linux) where MAUI can't even produce a desktop
  target here. Restyled (see "Visual/feature parity with the real app" below) to match the real
  Electron app's two-pane layout instead of a generic list+detail PoC screen: a persistent
  `SidebarView` (month calendar, equivalent of `CalendarNav.tsx`) beside a `DashboardView`
  (topbar + tabbed daily journal, equivalent of `App.tsx`'s `Dashboard` + `DayJournal.tsx`),
  both plain `UserControl`s with hand-written code-behind (no MVVM framework), wired together by
  `MainWindow`. See "MAUI vs. Avalonia" below for the two-project rationale.
- **`HealthMonitor.Companion`** — the Android phone helper app (plain `dotnet new android`,
  not MAUI, since it's a one-screen utility). One screen: type in the desktop's `ip:port`,
  tap "Sync workout to desktop", which `POST`s a `CompanionSyncRequest` (shared DTO from
  `HealthMonitor.Core`) to `CompanionServer`. Re-derived from `src/android/` + the original
  companion protocol, not a line-by-line port.
- **`HealthMonitor.Smoke`** — console app proving the whole loop without a device or emulator:
  synthesizes a FIT file → decodes it → merges it into the archive → starts `CompanionServer` →
  posts a workout to it over real HTTP → reads the day back and asserts both landed. See
  "Smoke test" below to run it yourself.

## Running it

```bash
cd dotnet
dotnet build                                            # Core + Smoke + Desktop (plain .NET, builds anywhere)
dotnet run --project HealthMonitor.Smoke                # end-to-end smoke test, see below
dotnet run --project HealthMonitor.Desktop              # real desktop UI — this one actually opens a window
```

Building the Android projects (`HealthMonitor.Maui`, `HealthMonitor.Companion`) needs the
`maui-android` workload (`dotnet workload install maui-android`) plus an Android SDK and a
JDK. On this dev machine neither was on the default search path (`dotnet build` failed with
`XA5300: The Android SDK directory could not be found`); rather than passing
`-p:AndroidSdkDirectory=... -p:JavaSdkDirectory=...` on every build, `dotnet/Directory.Build.props`
sets them for every project in this solution whenever the usual environment variables
(`ANDROID_HOME`/`ANDROID_SDK_ROOT`) aren't already set, so a plain `dotnet build` works:

```bash
dotnet build HealthMonitor.Maui -f net10.0-android
dotnet build HealthMonitor.Companion
```

Both produce an installable (signed, debug-keystore) `.apk` under each project's
`bin/{Debug,Release}/net10.0-android/`.

### Running on an Android emulator

An AVD was installed and booted in this environment to verify both Android apps actually run,
not just build:

```bash
# one-time setup (Android SDK was already present under ~/Android/Sdk; this adds the emulator
# itself plus a system image, which weren't installed yet)
export ANDROID_HOME=~/Android/Sdk JAVA_HOME=~/.jdks/jdk-21.0.13.1+2
export PATH=$PATH:$JAVA_HOME/bin:$ANDROID_HOME/platform-tools
sdkmanager "emulator" "platforms;android-34" "system-images;android-34;google_apis;x86_64"
avdmanager create avd -n HealthMonitorTest \
  -k "system-images;android-34;google_apis;x86_64" -d pixel_5

# boot it (needs /dev/kvm for hardware acceleration; this box had it)
$ANDROID_HOME/emulator/emulator -avd HealthMonitorTest -no-snapshot -no-boot-anim &
adb wait-for-device
# then poll `adb shell getprop sys.boot_completed` until it prints 1

# install + launch
adb install -r HealthMonitor.Companion/bin/Release/net10.0-android/com.companyname.HealthMonitor.Companion-Signed.apk
adb shell monkey -p com.companyname.HealthMonitor.Companion -c android.intent.category.LAUNCHER 1
```

This worked and both apps were confirmed rendering their real UI on the emulator (via
`adb exec-out screencap -p`, not by driving the emulator's window directly — see the caution in
"Known gaps" about the real display). Two gotchas came up along the way:

- **Debug builds crash on a raw `adb install`.** .NET for Android's debug configuration defaults
  to "Fast Deployment" (assemblies pushed separately from the apk, which only an IDE's deploy
  step does) — a plain `adb install` + launch crashes instantly with `monodroid: No assemblies
  found ... Assuming this is part of Fast Deployment`. Fixed by adding
  `<EmbedAssembliesIntoApk>true</EmbedAssembliesIntoApk>` to both `HealthMonitor.Companion.csproj`
  and (conditionally, for the `android` target only) `HealthMonitor.Maui.csproj`.
- **The companion app's phone→desktop sync needs cleartext HTTP explicitly allowed.** Modern
  Android (API 28+) blocks all cleartext (`http://`) traffic by default, including to
  `127.0.0.1`/the LAN — `HttpClient.PostAsync` just throws a generic connection failure. Fixed
  with `android:usesCleartextTraffic="true"` on `HealthMonitor.Companion`'s
  `AndroidManifest.xml` (acceptable for this LAN-only PoC; a real migration would scope this to
  specific hosts via a network security config, or use TLS, instead of enabling it globally).
  `JsonSerializer.Serialize(object)` also failed once past that (`JsonSerializerIsReflectionDisabled`
  — .NET for Android disables reflection-based JSON by default); fixed with a small
  source-generated `JsonSerializerContext` in `MainActivity.cs`.
- Verified end to end: typing the emulator's reachable address for the host
  (`adb reverse tcp:47321 tcp:47321` + `127.0.0.1:47321`) into the companion app and tapping
  "Sync workout to desktop" produced `Synced: {"results":[{"id":"...","status":"ok"}]}`, and the
  corresponding `day.json` on the host picked up the new `CompanionEntries` entry.

## Smoke test — what it actually proves

```
$ dotnet run --project HealthMonitor.Smoke
Archive root: /tmp/healthmonitor-smoke-xxxxxxxx
Wrote sample FIT file: /tmp/healthmonitor-sample-....fit (155 bytes)
Decoded: 1 activit(y/ies), 6 health reading(s)
Companion sync POST -> 200 {"results":[{"id":"w1","status":"ok"}]}
Day list: 2026/12/15
Day detail for 2026-12-15: 1 activities, 6 health readings, 1 companion entries
  Activity: Running at 2026-12-15 07:00:00Z, 1800s, HR avg 142
  Companion: [workout] Evening lifting session from Pixel 8 at 2026-12-15 18:30:00Z

SMOKE TEST PASSED: FIT import -> archive day-list -> day-detail, and companion HTTP sync -> archive, all verified.
```

This is the same flow the MAUI UI exercises by hand (`DayListPage`'s "Import sample FIT file"
button → `DayDetailPage`), plus the phone-side HTTP call, done headlessly so it runs in CI or
any dev box without a display, device or emulator.

## What's covered vs. out of scope for this PoC

| Area | Original (TypeScript/Electron) | This PoC |
|---|---|---|
| Local-first day archive (`day.json` per day) | ✅ | ✅ |
| FIT import (sessions) | ✅ | ✅ (via Garmin's official SDK) |
| FIT import (daily monitoring: steps/calories/HR) | ✅ | ✅ |
| FIT import (GPS tracks) | ✅ | ✅ lat/lon/heart-rate/altitude per point, Desktop (Avalonia) only — see "Visual/feature parity" below. MAUI doesn't surface it. |
| FIT import (sleep, stress) | ✅ | ❌ out of scope |
| Day list / day detail UI | ✅ (calendar + journal) | MAUI: ✅ simple list + detail, no calendar widget. Desktop (Avalonia): ✅ calendar sidebar + tabbed daily journal restyled to match the real app, now with a route-map tab (see "Visual/feature parity" below) |
| Phone companion sync (workouts/nutrition → desktop) | ✅ (paired, token-authed, discovery) | ✅ for one workout entry type, **no pairing/auth** — anyone on the LAN who has the IP can post; verified end-to-end on an Android emulator (phone app → HTTP → desktop archive) |
| Hevy gym-log sync (API/CSV import) | ✅ | ✅ Desktop (Avalonia) only — real Hevy API client (no CSV import); see "Visual/feature parity" below |
| Strength-workout display (exercises/sets/volume) | ✅ | ✅ Desktop (Avalonia) only, from a real Hevy import or synthetic sample data (see "Visual/feature parity" below) |
| Medical report uploads (PDF/txt/md, extracted data points) | ✅ (on branch `feat/medical-records-and-monthly-summary`, not yet merged) | ✅ Desktop (Avalonia) only — txt/md and PDF (via iText7) both fully parsed; see "Visual/feature parity" below |
| AI commentary (OpenRouter) | ✅ | ❌ out of scope |
| Google Drive backup mirror | ✅ | ❌ out of scope |
| Monthly AI summaries, vector index | ✅ (same unmerged branch) | ❌ out of scope — needs AI, which is out of scope for this whole PoC |

## MAUI vs. Avalonia — a side-by-side on this Linux box

Both UI projects implement the exact same screens over the exact same `HealthMonitor.Core`
(`ArchiveStore`, `FitImporter`, `CompanionServer`, `SampleFitGenerator`) — zero changes to Core
were needed for Avalonia, confirming it really has no UI dependency.

| | `HealthMonitor.Maui` | `HealthMonitor.Desktop` (Avalonia) |
|---|---|---|
| Can it target this machine's own OS (Linux) as a desktop app? | **No** — MAUI's only targets are Android, iOS, Mac Catalyst and Windows; there is no `net10.0-linux` | **Yes** — `net10.0` + `Avalonia.Desktop`, no special workload |
| Extra workload/SDK install needed | `dotnet workload install maui-android`, plus a located Android SDK + JDK, passed in via `-p:AndroidSdkDirectory=...` / `-p:JavaSdkDirectory=...` because neither was on the default search path | None — `dotnet new install Avalonia.Templates`, then an ordinary `dotnet build`/`dotnet run` |
| Build-only verification possible here | Yes, `.apk` builds and signs | Yes |
| **Actually seen rendering on screen in this environment** | **Yes** — once an AVD was installed and booted (see "Running on an Android emulator" above), the MAUI app's day-list and day-detail screens were confirmed on screen via `adb exec-out screencap`, including a full import → day-list → day-detail click-through | **Yes** — `dotnet run --project HealthMonitor.Desktop` opened a real window titled "Health Monitor (Avalonia PoC)" on this box's X display; screenshotted and confirmed the archive root, companion-server address and import/refresh buttons all rendered correctly |
| UI framework style | XAML + Shell routing (`ShellContent`, `GoToAsync`, `[QueryProperty]`) resolved through DI (`MauiProgram`'s `IServiceProvider`) | XAML (AXAML) + a single `MainWindow` swapping its `ContentControl` between two `UserControl`s, wired by hand in code-behind — no router, no DI container needed for something this small |
| Platform-specific code needed for this PoC's screens | None beyond the template's `Platforms/` folders (untouched) | None — `app.manifest` only |
| Confirmed quirk | Shell's `Items[0].Items[0].Items[0]` 3-level indexing to reach the root `ShellContent` from code | XAML compiler needs an explicit `DataType=` on each `DataTemplate` for compiled bindings to resolve (`AVLN2000` otherwise); no built-in `DisplayAlert`-style dialog API (used a `Console.WriteLine` stand-in for this PoC); **a sync-over-async deadlock** — see below — that only showed up once the archive had a day to summarize |

**A deadlock that only appears once there's data.** On the first ever run (empty archive) the
window showed fine; on a second run, with a day already archived, it silently stopped showing at
all — created an X11 window (visible to `xwininfo`) that never got mapped on screen or picked up
by the window manager, with no exception or console output (`.LogToTrace()`'s output needs an
explicit `Trace` listener to go anywhere, so nothing surfaced by default). Root cause: `DayListView`
summarized each archived day by blocking synchronously on an async load
(`LoadOrCreateAsync(day).GetAwaiter().GetResult()`), on the UI thread, during the window's own
construction — a classic sync-over-async deadlock, since that async file read genuinely yields on
this runtime and its continuation needs to resume back on the very UI thread that's blocked
waiting for it. With an empty archive, `Summarize` is simply never called, so the deadlock never
triggers — which is why the very first run looked fine. Fixed by making `Reload()`/`Summarize()`
properly `async`/`await` instead of blocking (`DayDetailView` already did this correctly, which is
why only the day-list screen was affected). A red herring along the way: Avalonia's GLX backend
logs `Renderer 'llvmpipe' is blacklisted` on this box (its only GL renderer is Mesa's software
rasterizer) — that looked like a plausible cause of the same symptom, but turned out to be benign;
Avalonia already falls back to its own software rendering path without needing to be told to.

**Recommendation:** split the UI the same way this PoC now does — **Avalonia for desktop
(Windows/Linux/macOS), MAUI for mobile (Android/iOS)** — rather than trying to force one
framework to cover both. MAUI's own desktop story is Windows-only (WinUI) with no Linux/macOS
desktop target at all, so a MAUI-only strategy would mean no native Linux/macOS desktop app,
full stop. Avalonia's own mobile story (Android/iOS via `Avalonia.Android`/`Avalonia.iOS`)
exists but is less mature and less documented than MAUI's, so mobile is better left to MAUI.
The cost of two UI projects is real (two sets of XAML to maintain for the same screens) but
it's a thin cost here precisely because `HealthMonitor.Core` carries all the actual logic —
both UIs in this repo are under 200 lines of code-behind each. The alternative worth naming:
**Uno Platform**, which (unlike Avalonia) targets desktop *and* mobile *and* WebAssembly from
one XAML dialect — untested in this PoC, but worth a spike before committing to the two-project
split if a single UI codebase matters more than using each framework for what it's strongest at.

## Visual/feature parity with the real app

`HealthMonitor.Desktop` originally looked nothing like the real Electron/React app — default
Avalonia Fluent styling over a generic day-list/day-detail layout. This is an incremental pass at
closing that gap, reading the real app's own renderer (`src/renderer/`) as the spec rather than
guessing:

- **Color/spacing/typography tokens** (`Theme.axaml`) lifted directly from
  `src/renderer/theme.css`'s dark palette (`--hm-ground`, `--hm-surface`, `--hm-vital`'s teal
  accent, the 8/12/16/20px radius scale, etc.) — PascalCased, `hm-` prefix dropped, as
  `SolidColorBrush` resources. The real app's self-hosted fonts (Manrope/Inter/JetBrains Mono,
  `src/renderer/assets/fonts/*.woff2`) aren't bundled for Avalonia yet, so this PoC falls back to
  the platform's default sans-serif/monospace — the single biggest remaining visual gap from the
  real app's look.
- **Control styling** (`HmControlStyles.axaml`) overrides Fluent2's own button chrome (including
  its `:pointerover`/`:pressed` states, which otherwise paint over an explicit `Background`
  setter with their own) rather than fighting it, matching `.hm-button`/`.secondary-button`/
  `.tab`/`.calendar-day` etc. from `styles.css`.
- **`SidebarView`** is the equivalent of `CalendarNav.tsx`: a 7-column, Monday-first month
  calendar, days with archived data highlighted (a plain dot — no sport-icon set yet, unlike the
  real `SportIcon` component), the selected day picked out, month navigation clamped to the
  archive's actual date range, brand mark + wordmark, "OWNED BY YOU" footer — same structure and
  interaction as the real component, simplified only where sport icons/activity-count styling
  would be (icons are TODO).
- **`DashboardView`** is the equivalent of `App.tsx`'s `Dashboard` topbar plus `DayJournal.tsx`:
  eyebrow/h1/lede header, status pills, a "Daily journal" panel with the real app's two simpler
  tabs (**Summary**, **Activities & data**) — its third tab (**Map & AI insights**: route map,
  Hevy workouts, AI commentary) isn't built yet, see below.
- Verified on screen: calendar day selection re-renders the journal panel, tab switching works,
  import still works end-to-end into the new layout. Screenshots in the side-session notes this
  work was reported through.

- **`TrendsView`** is the equivalent of `Trends.tsx`: the same four headline metric cards
  (archived days / total activities / distance recorded / most recent), a two-column row
  (distance-over-time bar chart + stress readings), and a three-column row (steps bar chart,
  heart-rate line chart, intensity-minutes). Charts are drawn with plain Avalonia primitives
  (`Border`-as-bar, `Polyline`+`Ellipse`-as-line) rather than a charting library — genuinely
  rendered, not placeholder text, but simpler than a real chart component (no axes/gridlines/
  tooltips, and point spacing doesn't stretch to fill the panel's full width yet). Stress and
  intensity minutes always show the real app's own "no verified data" empty-chart state in this
  PoC, because `HealthMonitor.Core`'s FIT importer doesn't decode those kinds yet (steps,
  active calories and heart rate only) — that's honest behavior parity, not a bug in this view.
  (Separately noticed, not fixed here since out of scope for a restyle: the sample FIT generator
  sets a steps field that the importer isn't actually picking up, so the Steps chart also shows
  empty even though it's wired to real data — worth a look in `HealthMonitor.Core` sometime.)

- **`SettingsView`** is the equivalent of `SettingsDialog.tsx`, scoped to the two sections this
  PoC can back with real functionality rather than building six tabs of UI with nothing behind
  them: **General** (an `Appearance` theme-option grid matching `ThemeSwitcher.tsx`'s layout —
  Dark is selected and is the only palette this PoC actually implements; System/Light render
  for visual parity but don't switch anything yet — plus a read-only archive-folder path) and
  **Phone companion** (the real live `CompanionServer` address/port, rather than faking the real
  app's pairing-code flow — `CompanionServer` has no pairing concept in this PoC, so the panel
  says so plainly instead of pretending). AI commentary / Google Drive / Hevy / Nutrition tabs
  aren't built: this PoC has no settings-persistence layer (`ArchiveConfig`) at all, so those
  would be pure non-functional UI chrome. Opened via a new "⚙ Settings" button in the topbar's
  header-actions, as a modal overlay matching `.modal-backdrop`/`.settings-dialog`.

- **`RouteMapView`** is the equivalent of `RouteMap.tsx` + `heartColors.ts`, as a new "Map" tab
  alongside Summary/Activities & data (shown only on days with a GPS-bearing activity; count
  badge like "Map (1)"). To get here, `HealthMonitor.Core` itself gained GPS support: `FitImporter`
  now decodes `RecordMesg` (lat/lon as semicircle→degree conversion, heart rate, altitude) and
  attaches each session's track points to its `Activity.Track`, and `SampleFitGenerator` emits a
  synthetic 24-point GPS loop with a heart-rate ramp so there's real data to render. The colour
  scale (`heartColor`/`heartRange`, 5th/95th-percentile based) is ported from `heartColors.ts`.
  - **Street map.** `RouteMapCanvas` is a small pan/zoom map (drag, Ctrl + scroll, double-click, or
    the +/− buttons) over OpenStreetMap tiles. `MapTiles` caches them for 30 days in
    `<LocalApplicationData>/HealthMonitor.Desktop/tiles`. Downloading tiles reveals the area being
    viewed to OpenStreetMap; untick *Street map* to stay offline. The route is never sent. Past
    three zoom levels in, each GPS point is drawn with its own heart-rate colour, like the real app.
  - **Direction arrows** run beside the route, always left of the way of travel, so an out-and-back
    road shows both directions.
  - **Focus areas.** `RouteFocus` (in `HealthMonitor.Core`) picks up to six stretches to work on:
    climbs, high effort at low speed, lost pace, the hardest effort, and the longest stop. Each is
    highlighted on the route and numbered, with a fly-out box and leader line giving its figures and
    a suggestion. Click a box to zoom to its stretch. Stretches are judged only against the same
    activity's typical flat speed and heart-rate spread, so results are not comparable between rides,
    and GPS cannot tell wind, surface or traffic from fatigue. The real app has the same analysis in
    `src/shared/routeFocus.ts`; keep the two in step.
  - **Import from watch** runs by itself when the watch is plugged in, or from the button. Files
    already backed up are skipped, and nothing on the watch is changed.
  - **Import my archive** copies every activity, gym workout and health reading the real app has archived on this computer (it finds
    the folder in that app's settings and only reads from it). **Import FIT files…** loads chosen
    files. The made-up sample run is in London, and its map says it is not your data.
  Verified on screen: imported sample day's Map tab shows the full coloured loop, legend and
  stats correctly. (Also fixed in passing: `MainWindow.RefreshAll()` used
  `Archive.ListDays().FirstOrDefault()` on an empty archive, which returns `0001-01-01` rather
  than null since `DateOnly` is a struct — surfaced as a broken empty-state day heading when
  testing against a freshly emptied archive; now checks `Count > 0` first.)

- **Strength-training workout display** is the equivalent of `DayJournal.tsx`'s `WorkoutDetail`
  and `DayWorkoutsCard` (not the literal `HevySection.tsx`, which turned out on reading the real
  renderer to be a *Settings* panel — API-key/CSV-folder fields plus Sync/Import buttons — rather
  than anything shown in the daily journal; see below for why that specific component wasn't
  built). `HealthMonitor.Core` gained a `StrengthWorkout`/`StrengthExercise`/`StrengthSet` model
  (mirroring the real app's `shared/archive.ts` types field-for-field) and `Activity.Workout`/
  `Activity.Source`. A real Hevy API client was later added (`HevyImporter`, see below); at the
  time this strength-training display was first built there wasn't one yet, so a new
  `SampleHevyGenerator` synthesizes one sample workout directly in memory (a 3-exercise "Leg &
  push day": squat/bench/RDL with warmup, normal, dropset and failure sets) behind an "Import
  sample Hevy workout" button, the same honesty pattern as `SampleFitGenerator`'s synthetic GPS
  loop — kept alongside the real importer for demoing without a Hevy Pro account. The data this
  produces is genuinely rendered, not
  placeholder text: the Activities & data tab shows the exercise/set-chip table (colour-coded by
  set type) inline under the activity, matching `WorkoutDetail`, and the Map tab shows a "Today's
  lifting" summary card (exercises/sets/reps/volume totalled across the day's workouts) when a day
  has no GPS route but does have a Hevy workout, matching `DayWorkoutsCard` — verified on screen
  for both cases (a day with a run + a workout, where the route wins the Map tab per the real
  app's own precedence; and a Hevy-only day, showing the fallback card).
  **`HevySection.tsx` itself (the Settings → Hevy tab) was deliberately not built**: it needs a
  settings-persistence layer this PoC doesn't have, and `SettingsView` already established the
  principle of not shipping settings UI with nothing real behind it (see its own section above) —
  building fake API-key/CSV-folder fields that can't save or sync anything would contradict that
  on its first outing for Hevy specifically. (The real Hevy import below gets its own small, honest
  piece of persistence — just the API key — rather than reopening that whole settings question.)

- **Real Hevy API import** (`HevyImporter` in `HealthMonitor.Core`, an "Import from Hevy" dialog in
  `HealthMonitor.Desktop`) replaces the "no API client" gap noted above. Calls Hevy's real public
  API directly (`developers.hevy.com`'s published OpenAPI spec, not a guess): `GET /v1/workouts`,
  paginated at Hevy's own max of 10 per page, authenticated with the `api-key` header a Hevy Pro
  user gets from Hevy → Settings → Developer. Each Hevy workout maps onto the same
  `Activity`/`StrengthWorkout` model the sample generator above produces, grouped by UTC day and
  merged into the archive exactly like a FIT import. The API key is saved to
  `<archiveRoot>/hevy-config.json` (via two new `ArchiveStore` methods) so it's only entered once —
  the one piece of settings persistence this PoC has, scoped to just this feature rather than a
  general `ArchiveConfig`. A bad key surfaces Hevy's own 401 as a plain-English message in the
  dialog rather than a stack trace or a silent no-op.
  Verified two ways, since a live end-to-end test needs a paid Hevy Pro account this environment
  doesn't have: (1) a mock-server test (HttpListener serving realistic multi-page JSON matching the
  published schema) proved the request/response cycle, pagination across pages, 401 handling, and
  the full exercise/set/volume/duration mapping are all correct; (2) live in the running app, typing
  a key and clicking "Import workouts" makes a real HTTPS call to `api.hevyapp.com` and correctly
  surfaces its real 401 response in the dialog — confirming the network path, headers and error
  handling work end-to-end against the real service, short of a Pro account's actual workout data.

- **Medical records** is the equivalent of `MedicalRecords.tsx`, from the still-unmerged
  `feat/medical-records-and-monthly-summary` branch (PR #5) — not from `main`, since that's where
  this component lives. Shown archive-wide below the daily journal, same position as the real
  app's layout (`DayJournal` → `MonthlySummary` → `MedicalRecords` → `Trends`; the
  `MonthlySummary` slot is skipped, it's AI-only). `HealthMonitor.Core` gained a `MedicalReport`/
  `MedicalDataPoint` model and an `ArchiveStore.ImportMedicalReportAsync`/
  `ListMedicalReportsAsync`/`RemoveMedicalReportAsync` trio (archive-wide storage at
  `<archiveRoot>/medical/<id>/`, unlike everything else in this PoC which is per-day), plus a
  `MedicalExtractor` that's a line-for-line port of the real app's `extract.ts`: the same
  conservative `label: number unit` regex and first-ISO-date heuristic, labelled in the UI as
  "extracted automatically, not verified" exactly as the real app does. Uploading uses Avalonia's
  `StorageProvider.OpenFilePickerAsync` (a real native file-picker dialog, not a stub) wired to a
  new "+ Upload report" button. **PDF text extraction is real**, via `MedicalExtractor.ExtractPdfText`
  (`iText7`'s `PdfTextExtractor` + `LocationTextExtractionStrategy`) — the .NET equivalent of the
  real app's `pdfjs-dist` usage. Same honest fallback as the real app for a scanned/photographed
  PDF with no text layer: no OCR on either side, so it's stored (backed up like everything else)
  but comes back `parse: NoText`. `.txt`/`.md` are read directly. Verified on screen: uploaded a
  synthetic lab-report `.txt` with 6 "label: value unit" lines, all 6 extracted correctly with
  units, report date picked out, parse status pill shown, then removed cleanly back to the empty
  state; separately, uploaded a real generated PDF with 7 such lines through the native file
  picker — all 7 data points and the report date extracted correctly from the PDF's text layer.
  **The monthly AI summary (`MonthlySummary.tsx`, the other half of that branch) was not
  built**: it needs the vector index and AI commentary infrastructure, and AI is out of scope for
  this whole PoC (see the table above) — building it would mean building a second, unrelated
  feature just to reach the one Hevy-adjacent branch that happened to bundle them together.

**What's deliberately deferred to later passes** (priority order given alongside the restyle
ask — not done yet, tracked here so "parity" doesn't silently mean "the easy 20%"):
- CSV-based Hevy import (the real API client is now built; a CSV export fallback is not).
- The light/system theme switcher actually switching the palette (currently layout-only).
- Settings persistence (`ArchiveConfig` equivalent) and the AI/Google Drive/Hevy/Nutrition tabs
  that would need it.
- Phone pairing (one-time code + per-device bearer token) in `CompanionServer` itself.
- A real charting library (axes, gridlines, tooltips, proper responsive spacing) in place of
  `TrendsView`'s hand-drawn primitives.
- The monthly AI summary (`MonthlySummary.tsx`) from the same unmerged medical-records branch —
  needs AI, which is out of scope for this whole PoC.

## Known gaps / blockers in this environment

- **.NET MAUI has no native Linux (or macOS, outside Mac Catalyst) desktop target.** Its only
  desktop target is Windows (`net10.0-windows10.0.19041.0`); the others are Android, iOS and
  Mac Catalyst. On this Linux dev machine the only workload that could be installed was
  `maui-android`, so `HealthMonitor.Maui` here is Android-only. This is why `HealthMonitor.Desktop`
  (Avalonia) exists — see "MAUI vs. Avalonia" above for the side-by-side and the resulting
  two-UI-project recommendation.
- **Android emulator window verification used `adb` only, not direct display/input driving.**
  This box's `DISPLAY` turned out to be the user's actual live desktop (other real windows —
  the IDE, a terminal, the Claude Code app itself — were visible behind the emulator window in
  a full-screen capture), so rather than clicking on the emulator's window with the mouse the
  way a person would, all verification went through `adb` (`exec-out screencap`, `shell input
  tap`/`text`, `logcat`) — a safer path that never moved the mouse or clicked anywhere outside
  the emulator's own input stream. The emulator and its helper processes were stopped once
  verification was done.
- **Passenger MCP tools could not be used for this work as requested.** The Passenger instance
  available to this session is bound to a different folder (`/home/macmint/Dev/demo/ConsoleApp1`)
  and reports it has no `DISPLAY` to open a window on, so every call (`open`, `workspace`, …)
  was refused. All of this was built and built-tested with the `dotnet` CLI directly instead.
- `CompanionServer` and the companion app have no pairing or token auth (unlike the original's
  6-digit pairing code + per-device bearer token) — fine for a PoC on a trusted LAN, not for
  anything beyond that.
