# Troubleshooting

- [Installing and updating](#installing-and-updating)
- [The window](#the-window)
- [The watch](#the-watch)
- [The phone](#the-phone)
- [Sleep](#sleep)
- [AI](#ai)
- [Food](#food)
- [Journal and medical records](#journal-and-medical-records)
- [The archive](#the-archive)
- [Reporting a problem](#reporting-a-problem)

## Installing and updating

### macOS says the app cannot be opened
The app is not signed with an Apple developer certificate. Try to open it once, then go to **System Settings, Privacy & Security**, scroll down and click **Open Anyway**. This is only needed after installing from the disk image, not after updates.

### Windows shows a SmartScreen warning
Choose **More info**, then **Run anyway**. The app is not code-signed.

### The app does not update itself
- **macOS:** it must be in **Applications**, not opened from the disk image.
- **Windows and Linux zip:** it must be in a folder you can write to, not `C:\Program Files`.
- **apt:** use `sudo apt update && sudo apt upgrade`.
- **Windows with Claude Desktop:** quit Claude, which keeps the app in use, and try again.

Press the version at the bottom left to check for an update and see the reason if one failed.

## The window

### It shows old information, or stops responding

Press **⟳ Refresh** beside the calendar, or F5 or Cmd+R (Ctrl+R on Windows and Linux). It reads everything again and shows the time it did.

If that does nothing, quit the app and open it again. Nothing is lost: the journal is saved as you write. The app notes when its window stopped answering or drawing in `stalls.log`, beside `settings.json` (see [Where the files are](#where-the-files-are)). The file has only dates and times. Include it when you [report the problem](#reporting-a-problem).

## The watch

### "Watch not connected"
1. Use a USB **data** cable. Many cables only charge.
2. Unlock the watch and connect it again.
3. Check that your computer shows a new drive with a `GARMIN` folder in it.
4. If it does, choose that drive as **Watch folder** in **Settings, General**.

If your computer never shows the drive, export activities from Garmin Connect (gear icon, **Export Original**) and use **Import FIT files…**.

### A day has an activity but no steps
Steps are in the watch's monitoring files, not in the activity. Connect the watch and press **Import from watch**.

## The phone

### The phone does not find the computer
1. Health Monitor must be open on the computer, or [kept running](SETTINGS.md#general) in the background.
2. Both must be on the same network. Guest Wi-Fi often keeps devices apart, and so can a VPN.
3. If your computer asks whether Health Monitor may use the local network or accept connections, allow it.
4. Otherwise enter the address by hand: it is in **Settings, Phone companion**, and the phone asks for it under **Not showing up? Enter it directly**.

The computer uses TCP port 47321 for syncing and UDP port 47322 for being found.

### "No pairing in progress" or "Too many wrong codes"
A code works once, for five minutes and five attempts. Press **Pair a phone** again for a new one.

### The phone does not say when a rest is over
With the screen off, the rest timer needs a notification. In a workout tap **Rest between sets**: if notifications are off, it says so and has a button to the setting. Versions up to 0.4.0 only vibrate while the app is open.

### A workout I edited or deleted is still the old one on the computer
Versions up to 0.4.0 did not pass these on. Update both the computer and the phone. Then open the workout on the phone, tap **Edit** and **Save**, and it is sent again. One you deleted before updating cannot be removed this way any more.

### The phone app will not install over the old one
Android only accepts an update signed with the same key. Use the app from a release, not one you built yourself. To switch, uninstall the old one first, but **sync before you do**: anything not yet sent is lost.

### Installing over USB does not work
Turn on **USB debugging** in the phone's Developer options, and tap **Allow** on the question it shows. The computer needs Google's [platform-tools](https://developer.android.com/tools/releases/platform-tools) (`adb`). Connect only one phone.

## Sleep

### No sleep is shown
The watch's own files hold no sleep length, so it has to come through the phone:

1. Sync the watch with **Garmin Connect** on the phone.
2. Let Garmin Connect write sleep to **Health Connect**, in its settings.
3. In HM Gym press **Sync sleep** and allow access to sleep.

Each sync sends the last 14 days.

## AI

### The key is not found
- Enter the variable's **name** in Settings, not the key.
- Check the name is spelled the same in `~/.zprofile` (macOS) or `~/.profile` (Linux).
- On Linux log out and in. On Windows restart the app.

### The address or model is refused
The address must start with `https://`, and must not contain a name, password or `?`. See [the addresses](SETTINGS.md#ai). On OpenRouter the model needs its provider in front, such as `openai/gpt-4o-mini`.

### A reply is discarded
Replies with numbers in them, or dates you have no data for, are thrown away because they cannot be checked. Ask again, or try another model.

## Food

### A food is missing, or its calories look wrong

The products were copied from labels by volunteers, so some are missing and some numbers are out of date. The label on the packet is always right.

- **Missing:** press **+ Add my own** on the Food tab and copy the numbers from the label. To help everyone, add the product to [Open Food Facts](https://world.openfoodfacts.org) too.
- **Wrong:** press **Change** beside what you logged and type the right calories. To keep the right numbers for next time, save it with **+ Add my own**. Yours come first when you search.

### "Work it out" does not work

It needs an [AI service](SETTINGS.md#ai), and says what is wrong above the results. Looking foods up by name works without one.

## Journal and medical records

### The journal only checks grammar
The app found no spelling dictionary. Versions from 0.5.0 come with English ones, so update first if your computer is set to English. They are not used on a computer set to another language, where they would mark every word as wrong.

For another language, or an older version, add a hunspell dictionary: a pair of files such as `fr_FR.aff` and `fr_FR.dic`.

- **Debian, Ubuntu and Mint:** `sudo apt install hunspell-en-gb`, or the package for your language.
- **macOS:** put the two files in `/usr/local/share/hunspell`. LibreOffice publishes [dictionaries for many languages](https://github.com/LibreOffice/dictionaries).
- **Windows:** adding your own is not supported yet.

Restart the app afterwards.

### "No extractable text"
The report is a scan or photo. It is kept, but its values cannot be read.

## The archive

### The archive folder is not available
The folder you chose is not there, for example because its drive is disconnected. Nothing is imported until it is back. Connect it and start the app again, or choose another folder in **Settings, General**.

### Restoring a backup
Close the app. Copy the contents of `HealthMonitor Backup/<computer name>` from your backup folder into the archive folder, and open the app again.

### Where the files are

| System | Folder |
|---|---|
| macOS | `~/Library/Application Support/HealthMonitor.Desktop` |
| Linux | `~/.local/share/HealthMonitor.Desktop` |
| Windows | `%LOCALAPPDATA%\HealthMonitor.Desktop` |

The archive is the `archive` folder inside it, unless you chose another. Settings are beside it, in `settings.json`.

## Reporting a problem

[Open an issue](https://github.com/Ashworx-Global/HealthMonitor/issues) with the version from the bottom left of the window, your operating system, and what you did. Issues are public, so leave out health data, keys and addresses.
