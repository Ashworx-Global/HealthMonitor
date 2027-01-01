# The phone app: HM Gym

An Android app (8.0 or later) that logs gym workouts, food and drink, and passes on your sleep from Garmin Connect. It sends them to Health Monitor on your computer over your own network. It has no account and uses no online service of its own.

![The Training and Food tabs](../docs/images/phone-app.png)

- [Set it up](#set-it-up)
- [Use it](#use-it)
- [Work on it](#work-on-it)

## Set it up

### 1. Install it
Either:

- **On the phone:** download `HealthMonitor-Companion-<version>.apk` from the [latest release](https://github.com/Ashworx-Global/HealthMonitor/releases/latest), open it, and allow installing unknown apps when asked.
- **Over USB:** turn on USB debugging on the phone, connect it, and press **Install on a phone over USB** in **Settings, Phone companion** on the computer. This needs [`adb`](https://developer.android.com/tools/releases/platform-tools).

### 2. Pair it

![The pairing code on the computer](../docs/images/settings-phone-pairing.png)

1. On the computer open **Settings, Phone companion** and press **Pair a phone**.
2. On the phone tap **Pair with computer** at the top right (**Pair a phone** in 0.4.0 and earlier), and choose your computer.
3. Enter the six-digit code. It works once, for five minutes.

If the computer is not listed, enter the address shown in Settings under **Not showing up? Enter it directly**.

### 3. Allow sleep (optional)
1. In Garmin Connect, let it write sleep to **Health Connect**.
2. In HM Gym tap **Sync sleep** and allow access.

The app asks for sleep only, and only reads it.

## Use it

**Training.** Tap **Start workout** and add exercises from the list, or type your own. Enter each set and tick it, which starts the rest timer. Sets can be warm-up, working, drop or to failure. A finished workout can be edited, deleted, or started again with **Repeat this workout**.

**Rest timer.** Tap **Rest between sets** in a workout to change how long it runs, from 15 seconds to 10 minutes. The phone vibrates when the rest is over. If the screen is off or you are in another app it shows a notification, so allow notifications when asked.

**Food.** Tap a drink, food or meal combo to log it, or use **Add something else**. The buttons are [chosen on the computer](../docs/SETTINGS.md#quick-add). An entry without calories is counted as unknown, not as zero.

**Syncing.** The app syncs when you open it or come back to it, after you log or change something, and when you tap **Sync now**. Entries stay on the phone until the computer has them, and sending something twice does no harm. If the computer's address changes, the phone looks for it again. Edits and deletions reach the computer too, which needs a version after 0.4.0 on both.

**Updates.** When your computer has a newer version, **App update ready** appears after a sync. Tap **Download & install**. It is offered again if you cancel.

Something not working? See [Troubleshooting](../docs/TROUBLESHOOTING.md#the-phone).

## Work on it

Kotlin and Jetpack Compose, in one module.

| Folder in `app/src/main/java/app/healthmonitor/companion` | What is in it |
|---|---|
| `ui/` | The screens. `App.kt` chooses the screen, and `AppViewModel.kt` holds the state and does the work |
| `model/` | Workouts, sets, food and drink, and how they are written as JSON |
| `data/` | `Store.kt` saves everything on the phone. `ExerciseLibrary.kt` is the exercise list |
| `sync/` | `SyncClient.kt` talks to the computer. `HealthConnectSleep.kt` reads sleep. `SyncRules.kt` decides what still has to be sent |
| `rest/` | The rest timer's alarm and notification |

### Build it

**On GitHub, with nothing to install.** Push a change under `android/` to any branch. The **Android test build** workflow runs the tests and builds an app signed with the release key, so it installs over the one on your phone. Download it from the run's page, under Artifacts. [More about test builds](../RELEASING.md#try-a-phone-app-change-without-a-release).

**On your computer.** You need JDK 17 and the Android SDK with platform 36. In this folder:

```bash
./gradlew :app:testDebugUnitTest
```

```bash
./gradlew :app:assembleDebug
```

An app built this way has another signature, so it cannot be installed over a released one. Uninstalling the released app first deletes what it has not synced.

The version comes from [`VERSION`](../VERSION), and the build number is the number of commits, so a phone never accepts an older build by mistake.

### How it talks to the computer

Plain HTTP on the local network, port 47321. The phone finds computers with a UDP broadcast on port 47322. Pairing swaps the code for a random key, and every other request must carry it. The connection is **not encrypted**, so use a network you trust.

| Request | What it does |
|---|---|
| `GET /v1/hello` | Says which computer this is. Needs no key |
| `POST /v1/pair` | Swaps the six-digit code for a key |
| `GET /v1/status` | Checks the connection, and whether there is an app update |
| `GET /v1/update/apk` | Downloads the update |
| `POST /v1/workouts`, `/v1/nutrition`, `/v1/sleep` | Sends entries. Each gets its own result, and repeats are safe |
| `POST /v1/deletions` | Removes workouts and food that were deleted on the phone. Nothing from the watch or Hevy can be removed this way |
| `GET /v1/nutrition-library` | Gets the quick-add list and meal combos |

The computer's side is in [`CompanionServer.cs`](../dotnet/HealthMonitor.Core/CompanionServer.cs) and [`PhoneSync.cs`](../dotnet/HealthMonitor.Core/PhoneSync.cs). Change both sides together, and remember that a phone may run an older version than the computer.
