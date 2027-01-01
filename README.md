# HealthMonitor

A desktop archive for a Garmin Forerunner 55, on Windows, macOS and Linux. It reads the watch, keeps the original FIT files, turns them into one JSON file and one Markdown summary per day, and shows them as a calendar, a daily scorecard, a food diary, maps and trends. Everything stays in a folder on your computer, with an optional backup to Google Drive. An Android companion app logs gym workouts, food and drink on your phone and adds them to the same archive.

**[Visit the website](https://ashworx-global.github.io/HealthMonitor/)** for downloads and these guides:

| Guide | What is in it |
|---|---|
| [Feature tour](docs/FEATURES.md) | Every part of the app, with pictures. Start here if you are new |
| [Settings](docs/SETTINGS.md) | Every setting, with pictures, including setting up AI |
| [The phone app](android/README.md) | Installing, pairing and using it, and working on it |
| [Troubleshooting](docs/TROUBLESHOOTING.md) | What to do when something does not work |
| [Install](#install) | Below, for every system |

![The dashboard: calendar on the left, the selected day on the right](docs/images/dashboard.png)

*The pictures in these guides show made-up data.*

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

Release copies check GitHub when they start and every six hours. A new version is downloaded, checked against its published checksum, swapped in and the app restarts. Your data is stored separately (`~/.local/share/HealthMonitor.Desktop` on Linux, `~/Library/Application Support/HealthMonitor.Desktop` on macOS) and is never touched. The version is always shown below the calendar: press it to check for a new one, or use **Settings, About and updates** (on a Mac also **Health Monitor, Check for Updates…**). Only the package for your system is downloaded. Turn automatic installs off there to be asked first. Copies installed with apt are updated by apt, and a copy run from source never updates itself.

### Android companion app

The phone app is bundled in every desktop package, so there is no app store and no extra download:

1. Install it on the phone once. Either open `HealthMonitor-Companion-<version>.apk` from the release page on the phone and allow *install unknown apps* when asked, or plug the phone in with USB debugging on and run `adb install HealthMonitor-Companion-<version>.apk`.
2. In the desktop app open **Settings, Phone companion, Pair a phone**, and enter the code in the phone app.
3. From then on, when the desktop app has a newer phone app than the one installed, the phone shows **App update ready** after a sync. Tap **Download & install**. The update comes from your computer over your own network.

Phone updates only install over an app signed with the same key, so always update through the desktop app or the release APKs, not a build you compiled yourself.

Maintainers: see [RELEASING.md](RELEASING.md) for how a release is built and published.

## Getting your data in

### From the watch
Plug it in with a USB **data** cable (charging-only cables carry no data). It shows up as a drive, and Health Monitor imports what is new by itself, or when you press **Import from watch**. It finds the watch by its `GARMIN` folder: under `/Volumes` on macOS, `/media/<user>`, `/run/media/<user>` and `/mnt` on Linux, and on any drive letter on Windows. The watch is only ever read.

### If the watch cannot be reached
- Unlock the watch, reconnect it, and check that your computer shows a new drive.
- Or export an activity from Garmin Connect (activity, gear icon, **Export Original**) and use **Import FIT files…**.
- Or put a copy of the watch's folder somewhere and choose it as **Watch folder** in **Settings, General**.

### From the earlier version of this app
Versions before 0.4 also came as an Electron app, which kept its days in a `GarminData` folder. **Import my archive** copies those days into this app and leaves that folder unchanged. It finds the folder in the old app's settings or in Google Drive. The time zone, AI service and Hevy settings are taken over too.

## Settings

[Every setting is explained with pictures here](docs/SETTINGS.md). In short:

| Tab | What is there |
|---|---|
| General | Theme (system, dark, light), archive folder, time zone, watch folder, reading archived watch files again, running in the background, starting at login |
| AI | An AI service for commentary, and Claude Desktop |
| Google Drive backup | Where to back up, and when |
| Hevy | API key, folder to watch, CSV import |
| Goals and badges | Your targets |
| Phone companion | Pairing, quick-add foods, installing the phone app over USB |
| About and updates | The version, checking for a new one, and whether to install it automatically |

A new archive folder is used after a restart. Your days are not moved: copy the contents of the old folder to the new one first.

With **Keep running when the window is closed**, the app stays in the menu bar or system tray and keeps receiving from your phone and importing from your watch.

## Google Drive backup

Install [Google Drive for desktop](https://www.google.com/drive/download/) and sign in. In **Settings, Google Drive backup**, choose your Drive (or any other folder), turn on automatic backup and press **Save**. The archive is then copied after imports and every hour while the app is open, to `HealthMonitor Backup/<computer name>` in that folder.

- The copy is **not encrypted** and holds everything, including your journal and medical reports. API keys are not in it.
- Nothing is ever deleted from the backup, so files you delete in the app stay there.
- The app copies files into the Drive folder. Whether they have been uploaded is shown by Google Drive itself.
- To restore, copy the contents of the backup folder into the archive folder.

## Hevy gym log

Gym workouts logged in [Hevy](https://www.hevyapp.com/) are shown beside your watch data. Use either way, or both, in **Settings, Hevy**:

**With an API key (Hevy Pro).** In Hevy, go to **Settings, Developer** and copy the key. Paste it in Settings, or put it in an environment variable and enter the variable's name. A pasted key is saved in a file that only your user account can read, outside the archive, and is only sent to Hevy. The first sync reads every workout. Later ones read what changed, including deletions. Hevy is also read after each watch import.

**With an export (any account).** In Hevy, go to **Settings, Export & Import data, Export workouts**. Import the file once with **Import a CSV file…**, or choose a folder to watch: new files in it are imported within a minute.

A workout that overlaps a gym session from the watch is joined to it: heart rate from the watch, exercises and sets from Hevy. Importing the same thing again adds nothing twice. An export has no workout IDs, so a workout deleted in Hevy is only noticed with an API key.

## Phone companion (Android)

The phone app (`android/`, package `app.healthmonitor.companion`) logs gym workouts, food and drink, and passes on sleep from Health Connect. It talks to your computer directly over your own network.

**Pairing.** Open **Settings, Phone companion, Pair a phone** and enter the six-digit code in the phone app. The phone finds the computer by itself. If your router or a VPN prevents that, type in the address shown in Settings.

**Food and drink.** You decide which drinks, foods and meal combos the phone shows, in the same tab. What you log appears on the day's [Food tab](docs/FEATURES.md#food) on the computer, where you can look up calories and add more.

![The phone app: gym workouts, and food and drink](docs/images/phone-app.png)

[The phone app's guide](android/README.md) has every step, including sleep.

**Installing over USB.** Turn on USB debugging on the phone, connect it, and press **Install on a phone over USB**. This needs Android platform-tools (`adb`), and the app tells you if they are missing.

## AI and analysis

AI is optional, and off until you set it up. Any **OpenAI-compatible chat-completions** service works, for example OpenRouter, OpenAI or Groq.

1. Put your API key in an environment variable, never in the app. On macOS add `export OPENROUTER_API_KEY="..."` to `~/.zprofile`, on Linux to `~/.profile` (log out and in if the app does not find it). On Windows use *Edit environment variables for your account*.
2. In **Settings, AI**, fill in the service's address (for OpenRouter `https://openrouter.ai/api/v1/chat/completions`), the variable's **name** and a model. **Get the list** asks the service which models it has.

[The steps with pictures, and other services' addresses](docs/SETTINGS.md#ai).

New days then get a short comment when they are imported (the newest seven of an import). For any other day press **Ask AI about this day**, and for a month press **Write a summary** in the monthly summary.

### What is sent

| When | What the service gets |
|---|---|
| A day | That day's totals and those of the days before it: steps, heart rate, stress, intensity minutes, activities, and calories, protein and water added up |
| **Work it out** on the Food tab | The words you typed in the box, and nothing else |
| A month, only when you press the button | The month's daily totals, and the values read from up to five related medical reports |

Never sent: routes, FIT files, your journal, the names of what you ate (except what you type for **Work it out**), the names or text of reports, or anything that identifies the watch. Commentary and summaries may not contain numbers and may only mention dates in your data, otherwise they are discarded. They are marked as written by AI and are not medical advice. If something goes wrong the app says why.

### Claude Desktop

You can also use [Claude Desktop](https://claude.ai/download), without an API key. Press **Add to Claude Desktop** in **Settings, AI** and confirm the install in Claude. Then ask, for example, *"Compare my last two weeks in Health Monitor"* or *"Write commentary for yesterday and save it"*. Claude can list days, read daily totals and save commentary under the rules above. What it reads is sent to Anthropic as part of your chat. Press the button again if you move the app. On Windows, quit Claude Desktop if an update does not install, because Claude keeps the app in use.

## The archive

The archive is a folder of ordinary files. Each day is `YYYY/MM/DD/` with:

- `raw/<sha256>-<name>`: the original FIT files and Hevy workouts, never changed
- `data/day.json`: activities (with routes), health readings, sleep, food and phone entries
- `summary.md`: a summary. Text you write outside its markers is kept.
- `journal.md`: your journal entry

Foods you added yourself are in `my-foods.json`. Medical reports are in `medical/`, and monthly summaries, goals and Hevy's sync state beside the years. A reading that is missing is left out, never written as zero. The watch's own sleep files hold awake markers but no durations, so sleep comes from the phone.

**Read archived watch files again** in Settings adds what this version can read from your saved FIT files and an older version could not.

Route maps can show streets from OpenStreetMap, which reveals the area you are looking at to its servers. Untick *Street map* to stay offline. Focus areas on the route are worked out on your computer by comparing each stretch with the rest of the same activity.

## Development

The desktop app is C# with [Avalonia](https://avaloniaui.net/) and needs the [.NET SDK](https://dotnet.microsoft.com/download), version 10 or later. In VS Code, install the recommended C# extension and press F5. Or:

```bash
dotnet run --project dotnet/HealthMonitor.Desktop
```

With only a newer .NET than 10 installed, set `DOTNET_ROLL_FORWARD=Major` first. The projects and the checks are described in [dotnet/README.md](dotnet/README.md), the phone app in [android/README.md](android/README.md#work-on-it), and building a release in [RELEASING.md](RELEASING.md).
