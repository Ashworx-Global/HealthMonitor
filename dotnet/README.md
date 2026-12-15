# HealthMonitor — .NET MAUI proof of concept

An exploration of whether this app's local-first architecture — a FIT-import archive of one
JSON file per day, plus an Android phone companion that syncs workouts over the LAN — still
holds up rewritten in .NET MAUI / .NET 10. **This is a PoC, not a migration**: it proves the
core loop works end to end, not full feature parity with the Electron app in the rest of this
repo (which this PoC does not touch).

## Projects

- **`HealthMonitor.Core`** — plain .NET 10 class library, no UI dependencies.
  - `DayData.cs` — the day's domain model (`Activity`, `HealthMetric`, `CompanionEntry`, `SourceRef`).
  - `ArchiveStore.cs` — the local-first archive: `<archiveRoot>/yyyy/MM/dd/data/day.json`, same
    layout as the existing TypeScript app's `src/main/archive/`. Load/save/list/merge.
  - `FitImporter.cs` — decodes a Garmin `.fit` file using Garmin's own official FIT SDK
    (NuGet `Garmin.FIT.Sdk`), mapping session + monitoring messages onto the domain model.
    Equivalent to `src/main/fit/decode.ts`, but only session summaries + daily monitoring
    (steps/calories/heart rate) — no GPS tracks, sleep or stress for this PoC.
  - `SampleFitGenerator.cs` — writes a tiny synthetic `.fit` file with the FIT SDK's encoder,
    so the import flow can be exercised without a real Garmin device or Connect export.
  - `CompanionServer.cs` — minimal local HTTP receiver for the phone companion app
    (`POST /v1/sync`), equivalent to `src/main/companion/server.ts`. No pairing/auth in this
    PoC (the original has a 6-digit pairing code + per-device bearer tokens — worth adding if
    this PoC becomes a real migration).
- **`HealthMonitor.Maui`** — the cross-platform UI shell. `DayListPage` lists archived days
  and has an "Import sample FIT file" button; `DayDetailPage` shows a day's activities, health
  readings, and companion-app entries. Starts `CompanionServer` on `OnAppearing` and shows the
  address phones should sync to.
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
dotnet build                                            # Core + Smoke (plain .NET, builds anywhere)
dotnet run --project HealthMonitor.Smoke                # end-to-end smoke test, see below
```

Building the Android projects (`HealthMonitor.Maui`, `HealthMonitor.Companion`) needs the
`maui-android` workload (`dotnet workload install maui-android`) plus an Android SDK and a
JDK. On this dev machine neither was on the default search path, so they're passed explicitly:

```bash
dotnet build HealthMonitor.Maui -f net10.0-android \
  -p:AndroidSdkDirectory=/home/macmint/Android/Sdk \
  -p:JavaSdkDirectory=/home/macmint/.jdks/jdk-21.0.13.1+2

dotnet build HealthMonitor.Companion \
  -p:AndroidSdkDirectory=/home/macmint/Android/Sdk \
  -p:JavaSdkDirectory=/home/macmint/.jdks/jdk-21.0.13.1+2
```

Both produce an installable (signed, debug-keystore) `.apk` under each project's
`bin/Debug/net10.0-android/`. With a device or emulator attached (`adb devices` shows one),
`dotnet build -t:Run -f net10.0-android ...` or Visual Studio/Passenger's Run would install and
launch it; this environment has the Android SDK's platform-tools and build-tools but no
emulator image and no physical device attached, so that last step is unverified here — see
"Known gaps" below.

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
| FIT import (GPS tracks, sleep, stress) | ✅ | ❌ out of scope |
| Day list / day detail UI | ✅ (calendar + journal) | ✅ (simple list + detail; no calendar widget, no map) |
| Phone companion sync (workouts/nutrition → desktop) | ✅ (paired, token-authed, discovery) | ✅ for one workout entry type, **no pairing/auth** — anyone on the LAN who has the IP can post |
| Hevy gym-log sync | ✅ | ❌ out of scope |
| AI commentary (OpenRouter) | ✅ | ❌ out of scope |
| Google Drive backup mirror | ✅ | ❌ out of scope |
| Monthly summaries, `summary.md` | ✅ | ❌ out of scope |

## Known gaps / blockers in this environment

- **.NET MAUI has no native Linux desktop target.** Its only desktop target is Windows
  (`net10.0-windows10.0.19041.0`); the others are Android, iOS and Mac Catalyst. On this Linux
  dev machine the only workload that could be installed was `maui-android`, so "desktop" for
  this PoC is really "runs as an Android app" — if the real migration target is a Linux/macOS
  desktop app, MAUI itself is the wrong framework for that OS and something like Avalonia or
  Uno Platform (which do support Linux/GTK) would need evaluating instead. `HealthMonitor.Core`
  has no UI dependency, so it's reusable regardless of that choice.
- **No Android emulator or device in this environment.** `adb devices` lists nothing, and no
  emulator system image is installed (would need `sdkmanager` to fetch one, plus hardware
  acceleration that may not be available here either). Both Android `.apk`s build and sign
  successfully, but neither has actually been launched and clicked through on a screen — only
  verified by the headless `HealthMonitor.Smoke` console app, which exercises the same Core
  logic the UI calls.
- **Passenger MCP tools could not be used for this work as requested.** The Passenger instance
  available to this session is bound to a different folder (`/home/macmint/Dev/demo/ConsoleApp1`)
  and reports it has no `DISPLAY` to open a window on, so every call (`open`, `workspace`, …)
  was refused. All of this was built and built-tested with the `dotnet` CLI directly instead.
- `CompanionServer` and the companion app have no pairing or token auth (unlike the original's
  6-digit pairing code + per-device bearer token) — fine for a PoC on a trusted LAN, not for
  anything beyond that.
