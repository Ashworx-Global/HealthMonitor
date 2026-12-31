# Health Monitor: a tour

Health Monitor keeps everything your Garmin watch, your Android phone and your gym log record in one folder on your own computer, then turns it into a calendar, a daily scorecard, a journal, trends and a few honest observations. Nothing is uploaded anywhere unless you switch on the optional AI commentary, backup or Hevy sync.

Every screenshot below is the real app running on the author's own archive (199 days, 210 sessions). Things that would identify a place or a device, such as route maps, addresses and the computer's name, are left out or blurred, and the journal text is example text.

- [The calendar](#the-calendar)
- [A day at a glance: scorecard, goals and badges](#a-day-at-a-glance)
- [Activities and recorded data](#activities-and-recorded-data)
- [Journal with spelling and grammar help](#journal)
- [Health timeline](#health-timeline)
- [Sleep and overnight recovery](#sleep-and-overnight-recovery)
- [Trends](#trends)
- [Goals and badges settings](#goals-and-badges)
- [Monthly summary and AI](#monthly-summary-and-ai)
- [Backup, Hevy and running in the background](#backup-hevy-and-running-in-the-background)
- [Android companion app](#android-companion-app)
- [Quick add foods, drinks and meal combos](#quick-add-and-meal-combos)
- [Installing and updating](#installing-and-updating)
- [Principles](#principles)

![The dashboard](images/dashboard.png)

The window has two parts: the **calendar** on the left and the **day** on the right. Pick a day and everything on the right is about that day. Scroll down for the journal, medical records, the health timeline, sleep patterns and trends.

## The calendar

![Calendar with activity icons](images/calendar.png)

Each day shows what was captured for it: a bike for a recorded activity, arrows for a gym session, footprints for a step count, a pen for a journal entry, and a dot for health readings only. Days with nothing at all are dimmed, so gaps are obvious at a glance. The header counts your active days for the month.

## A day at a glance

![Day scorecard with badges](images/day-scorecard.png)

The scorecard answers "how did this day go?" with numbers you can verify:

| Item | Where it comes from |
|---|---|
| Steps | the watch's monitoring file, against your steps goal |
| Active time | recorded activities, against your active-minutes goal |
| Sleep | read from Garmin Connect through Health Connect on the phone, against your sleep goal |
| Water | drinks logged on the phone with "water" in the name |
| Calories in | foods and drinks logged with calories, against your calorie budget |
| Activity calories | the watch's estimate for recorded activities (not your whole day's burn) |
| Journal | minutes and words written, with how you felt before and after |
| Resting heart rate, stress | the watch's own readings, shown for context |

A few rules keep it honest. A missing reading is shown as *no data*, never as zero. A goal you set to 0 is switched off and never counts for or against you. The wording never makes medical claims. And where a number is missing the card says why, for example "the watch keeps steps in its Monitor file, so plug it in to import them".

Below the scorecard are the day's recorded activity, health readings, a comparison with your recent similar activities, and, if you turned it on, AI commentary that cites the dates it looked at.

### Badges

Every day earns a badge from how many of its goals you met:

| Badge | What it takes |
|---|---|
| Bronze | two goals met |
| Silver | three goals met |
| Gold | four goals met |
| Platinum | everything measured was met, and at least five things were measured |

Your totals, current streak and best streak sit under the scorecard. Because a goal with no reading cannot be met, logging more (water, food, sleep, a journal entry) is what unlocks the higher badges, and the more complete the data, the better the decisions it supports.

## Activities and recorded data

![A day with a ride](images/day-with-activity.png)

An ordinary riding day. The activity is listed with its distance, heart rate, calories and climb, followed by "focus areas" the app spotted in the ride (a climb, a stretch of high effort at low speed, a long stop). The sleep line reads "91% of your 7 h goal" with its stages, taken from the phone.

![A strength day with watch readings](images/day-gym-and-health.png)

A strength day logged in Hevy, with the watch's resting heart rate and stress for the same day. This day earned no badge, and the card says how many more goals would earn Bronze.

The three tabs on each day are **Summary**, **Activities & data** (every activity, the phone's entries for the day and which kinds of reading were captured) and **Map**, which draws GPS routes for activities that have them. Maps are not pictured here, to keep locations private.

## Journal

![Journal editor with spelling suggestions](images/journal.png)

A few minutes of writing is tracked on the health timeline, and you can rate how you felt before and after (1 to 5) to see whether it helps. The editor writes Markdown with a toolbar (bold, italic, headings, lists, checkboxes, quotes, links and `[[wiki links]]`) and a live preview. **Give me a prompt** suggests something to write about when you are stuck.

Spelling and grammar are checked as you write, on your computer, with the same dictionaries LibreOffice uses. Suggestions are only suggestions: click one to apply it, **Ignore** it, or **Add to dictionary**. In the example, "Teh" and "Tomorow" are flagged. Your words are never changed unless you click.

You can export a day, all your journals, or the whole folder, and copy the text. The journal is plain Markdown in your archive, so it stays readable without this app.

**Medical records** sits just below. PDFs, text and Markdown reports are copied into the archive and read on your computer. A scanned report with no text layer is stored and clearly marked "no extractable text" instead of guessed at.

## Health timeline

![Health timeline](images/health-timeline.png)

Everything on one time axis: activity minutes, heart rate, stress, steps, intensity and journal minutes, over 30 days, 90 days, a year or everything. Dots on the marker lane are prompts: amber for "worth a look" (a jump in training load, a drop in activity, a resting heart rate change) and green for "going well" (a journaling streak, weeks above 150 active minutes, feeling calmer after writing). Click a dot or a list item to focus that day on every track. The lists are prompts for attention, not medical advice, and days that were never imported are treated as unknown, not as rest.

## Sleep and overnight recovery

![Sleep and recovery](images/sleep-and-recovery.png)

The Forerunner 55 saves sleep files, but they hold only awake markers, not durations or stages. Rather than guess, the app says so in plain words and shows what it can verify: overnight heart rate, breathing and stress when you wear the watch to bed, **when you train** (a histogram of start times, with a plain reading of what an early-alarm rhythm means for sleep) and how many of the last 28 days had a recorded activity. Real sleep stages come from the phone, which reads them from Garmin Connect through Health Connect, and they appear on the day scorecard.

## Trends

![Trends](images/trends.png)

Archive totals (days, sessions, distance) and charts of distance, stress, steps, heart rate and weekly intensity over your whole history.

## Goals and badges

![Goals settings](images/settings-goals.png)

**Settings, Goals and badges** holds your own targets: steps, active minutes, water, sleep and a calorie budget. Everything is your number, nothing is a recommendation. Setting one to 0 turns it off. The same page explains how badges work.

## Monthly summary and AI

AI is off until you choose a service in **Settings, AI**. New days then get a short comment, **Ask AI about this day** does the same for any other day, and **Write a summary** looks back over a whole month and suggests areas to improve. The app says when a month has gained data since its summary was written.

A day's comment sends daily totals. A month also sends the values read from up to five related medical reports, which is why it is only ever made when you press the button. Routes, files, journal text and report text are never sent, and a reply that contains numbers or dates you have no data for is thrown away.

**Add to Claude Desktop** lets you ask Claude about your archive instead, without an API key.

## Backup, Hevy and running in the background

- **Google Drive backup** copies the archive into your Drive folder after imports and every hour. It never deletes anything there.
- **Hevy** workouts come in with an API key or from exported CSV files, and are joined to the gym session your watch recorded at the same time.
- **Keep running when the window is closed** leaves the app in the menu bar or system tray, so the phone and the watch can sync at any time. **Start when I log in** starts it by itself.
- **Themes:** dark, light, or whichever your computer uses. The screenshots here use dark.

## Android companion app

![The Android app](images/phone-app.png)

The companion app has two tabs. **Training** records gym workouts (exercises and sets) and **Food** logs drinks and food in one tap, shows today's log first, and confirms every tap. A daily line adds up the day's calories and water, and says how many entries have no calories, so an unknown never counts as zero. The same app reads sleep from Health Connect, and sends it all to the desktop over your own network.

![Pairing in settings](images/settings-phone-pairing.png)

**Pairing** uses a one-time six-digit code that expires after five minutes or five wrong guesses, and gives each phone its own private key, so only phones you pair can send anything. The computer announces itself on the local network, so there is usually nothing to type. Over a USB cable the phone can use `127.0.0.1` through `adb reverse`. Syncing the same thing twice is safe: workouts, meals and nights are stored by id. The screenshot is from a packaged release build, so it names the phone app bundled with it.

### Quick add and meal combos

![Quick add editor](images/settings-quick-add.png)

You decide which buttons the phone shows. Each drink or food has one or more servings with an optional volume and calories. Adding a name that is already in the list adds a serving to it (or updates the one with the same label), and the phone picks up changes the next time it syncs.

![Meal combos](images/settings-meal-combos.png)

A **meal combo** logs every item in a meal with one tap. Type the items separated by commas and add calories if you like (`apple=95, tomato=22`). The example is a mixed salad.

## Installing and updating

![Updates in settings](images/settings-updates.png)

Download links, the apt repository for Debian, Ubuntu and Mint, and the zips for Windows, macOS and Linux are in the [README](../README.md#install). Release copies look for a new version on GitHub when they start and every six hours, check the download against its published checksum, replace their own files and restart. Your archive is stored elsewhere and is never touched, and a bad download leaves the working version in place. The version is always shown below the calendar; press it to check for a new one. In **Settings, About and updates** you can turn automatic installs off to be asked first. A copy that cannot update itself offers the right download for your system instead. The release also carries the Android app, and the desktop app offers it to paired phones, so no app store is involved.

The screenshot is from a packaged release build, which shows its version and platform. A copy installed with apt leaves updating to `sudo apt upgrade`.

## Principles

- **Yours.** Files live in a folder you choose, in plain JSON and Markdown. Back it up like any folder, or let the app do it.
- **Verified readings only.** The app shows what the watch and phone recorded, says when it has nothing, and never fills a gap with a guess.
- **Not medical.** Observations are descriptive, labelled as such, and never diagnoses.
- **Private by default.** The phone talks only to your computer, over your own network. What can leave your computer is your choice: AI (daily totals, and report values for a monthly summary), backup to your own Drive, Hevy sync, and street maps. The app also asks GitHub whether there is a new version.
