# The desktop app's code

| Project | What it is |
|---|---|
| `HealthMonitor.Core` | Everything without a window: the archive, reading FIT files, the watch, the phone's sync, Hevy, AI, backup, updates |
| `HealthMonitor.Desktop` | The app, made with Avalonia. Each screen is a view with its code beside it, held together by `MainWindow` |
| `HealthMonitor.Smoke` | The checks. They need no watch, phone or internet |
| `HealthMonitor.Maui`, `HealthMonitor.Companion` | Early Android experiments. Not released: the phone app is in [`../android`](../android) |

## Run and check

```bash
dotnet run --project HealthMonitor.Desktop
```

```bash
dotnet run --project HealthMonitor.Smoke
```

The second runs the whole path once: a made-up FIT file and a phone sync into an archive and back out. Add a name to run one group of checks instead: `goals`, `companion`, `score`, `journal`, `insights`, `spelling`, `updater`, `drive`, `features` or `views`. A release runs all of them.

`dotnet build` in this folder also builds the two Android experiments, which need the `maui-android` workload and an Android SDK. Build one project, as above, to avoid that.

## Where things are

- **Archive:** `ArchiveStore.cs` reads and writes it, and `DayData.cs` is what a day holds. It is the only place that touches a day's files.
- **Imports:** `WatchImporter`, `PhoneSync`, `HevySync` and `MainAppArchive` (days from the earlier Electron version) all add to days through `ArchiveStore`, and can safely be repeated.
- **Settings:** `AppSettings.cs`, in `settings.json` beside the archive. It holds the names of environment variables, never keys. A pasted Hevy key has its own file, which backups do not reach.
- **AI:** `AiClient.cs` sends, `DayInsights.cs` and `MonthlySummary.cs` decide what is sent and check what comes back.
- **Claude Desktop:** `ClaudeServer.cs`. Claude starts the app with `--claude-server`, and it then answers on standard input and output without opening a window.
- **Colours:** `Palette.cs` has the dark and light value of each, and `HmControlStyles.axaml` the look of buttons, panels and text.
- **Updates and packaging:** `Updater.cs`, `UpdateManager.cs` and the scripts described in [RELEASING.md](../RELEASING.md).

## Good to know

- The data folder is `HealthMonitor.Desktop` in `~/Library/Application Support` (macOS), `~/.local/share` (Linux) or `%LOCALAPPDATA%` (Windows). To try something without touching your own data on a Mac, start the app with `CFFIXED_USER_HOME` set to a folder that contains `Library/Application Support`.
- Never wait for an async load on the window's thread (`.Result`, `.GetAwaiter().GetResult()`): it hangs the app as soon as there is data to read.
- Parse and write numbers in files with `CultureInfo.InvariantCulture`. Many computers use a decimal comma.
