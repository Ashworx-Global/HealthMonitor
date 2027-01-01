# Health Monitor: a tour

Health Monitor keeps what your Garmin watch, your Android phone and your gym log record in one folder on your own computer, and turns it into a calendar, a daily scorecard, a journal, maps and trends. Nothing leaves your computer unless you switch on something that sends it, such as AI commentary, backup or Hevy sync.

The pictures show the real app, with **made-up data**. The rides, readings, journal, medical report and AI text are all invented.

- [The window](#the-window)
- [The calendar](#the-calendar)
- [A day at a glance](#a-day-at-a-glance) and [badges](#badges)
- [The day's summary](#the-days-summary)
- [Food](#food)
- [Activities and data](#activities-and-data)
- [Route maps](#route-maps)
- [Journal](#journal)
- [Medical records](#medical-records)
- [Monthly summary](#monthly-summary)
- [Health timeline](#health-timeline)
- [Sleep and overnight recovery](#sleep-and-overnight-recovery)
- [Trends](#trends)
- [The phone app](#the-phone-app)
- [Principles](#principles)

Looking for something else? [Install](../README.md#install) · [Every setting](SETTINGS.md) · [The phone app](../android/README.md) · [Troubleshooting](TROUBLESHOOTING.md)

## The window

![The dashboard: calendar on the left, the selected day on the right](images/dashboard.png)

The **calendar** is on the left and the selected **day** on the right. Below the day are the journal, medical records, monthly summary, timeline, sleep and trends.

| Button | What it does |
|---|---|
| Settings | Opens [Settings](SETTINGS.md) |
| Refresh | Reads the archive again. The same button is beside the calendar, where it is always in view; F5 or Cmd+R (Ctrl+R) does it too |
| Import from watch | Copies what is new from a connected watch. This also happens by itself when you plug it in |
| Import FIT files… | Adds files exported from Garmin Connect |
| Sync Hevy | Reads new, changed and deleted workouts from Hevy |
| Import my archive | Copies the days kept by the earlier (Electron) version of this app |
| Add made-up sample run, Import sample Hevy workout | Made-up data for trying the app |

The line below the buttons shows whether the watch is connected, whether the archive folder is available, and the address your phone uses.

**Version** at the bottom left shows which version you have. Press it to check for a new one.

The app can be dark, light, or match your computer:

![The same window in the light theme](images/dashboard-light.png)

New things show up by themselves: from the phone within a second, and from Claude or another program within half a minute. If you left the window open on today, it moves to the new day when you come back to it the next morning.

## The calendar

<img src="images/calendar.png" alt="Calendar with an icon for each kind of data" width="247">

Icons show what each day holds: a bike or runner for an activity, a dumbbell for a gym session, footprints for steps, a pen for a journal entry, and a dot when there are only health readings. Days with nothing are dimmed. The line under the month counts its active days.

## A day at a glance

![Day scorecard with badges](images/day-scorecard.png)

| Item | Where it comes from |
|---|---|
| Steps | The watch, against your steps goal |
| Active time | Recorded activities, against your active time goal |
| Sleep | Garmin Connect, read by the phone app through Health Connect, against your sleep goal |
| Water | Drinks with "water" in the name, from the Food tab or the phone. Sweet ones, such as tonic water, do not count |
| Calories in | Food and drink logged with calories on the [Food tab](#food) or the phone, against your budget |
| Activity calories | The watch's estimate for recorded activities, not your whole day |
| Journal | Words and minutes written, and how you felt before and after |
| Resting heart rate, stress | The watch's readings, shown for context |

A missing reading is shown as missing, never as zero, and the card says why. A goal set to 0 is switched off and does not count.

### Badges

| Badge | What it takes |
|---|---|
| Bronze | Two goals met |
| Silver | Three goals met |
| Gold | Four goals met |
| Platinum | Every goal that was measured, with at least five measured |

Totals and streaks are below the scorecard. A goal without a reading cannot be met, so logging more of your day unlocks the higher badges.

## The day's summary

![The facts for a day, followed by AI commentary](images/day-summary.png)

Below the scorecard are the facts for the day: activities with their focus areas, health readings, and how a ride compares with your recent ones. If you have set up [AI](SETTINGS.md#ai), its comment follows, always marked as AI commentary and not medical advice. **Ask AI about this day** requests one.

The same text is saved as `summary.md` in the day's folder. Anything you write there outside the app's markers is kept.

## Food

![The Food tab: calories left, looking up food, and the day's meals](images/food.png)

Every day has a **Food** tab, for what you ate and drank. Go to another day in the calendar to fill in one you missed.

**Look it up.** Type a food, with an amount if you like: `2 eggs`, `250 ml amasi`, `2 slices brown bread`. Matches from the food list appear as you type. Pick one, or press Enter for the first, and it goes on **your plate**. Change the amount there, choose the meal and press **Add**. Nothing is logged before that, and **Undo** takes it back.

**Describe a whole meal.** Type it in your own words, such as *pap and wors with a little tomato gravy and a glass of Coke*, and press **Work it out**. The [AI service](SETTINGS.md#ai) you set up splits it into foods and amounts for you to check. Only the words in the box are sent.

**Add again.** What you have most often, each meal of the day before, or that whole day, with one click.

Each item says where its calories came from:

| Mark | What it means |
|---|---|
| Food list | Looked up in the list that comes with the app |
| AI estimate | The list does not have it, so AI estimated it. Change it if you know better |
| Yours | You entered or changed it |
| Phone | Logged on the phone |

**Change** corrects an amount, its calories or its meal, and adds calories to something logged on the phone without any. **Put on phone** there makes it a quick-add button on the phone.

**Show kJ** switches the tab to kilojoules, as on South African labels. Your daily budget is under [Goals and badges](SETTINGS.md#goals-and-badges). Calories burned in activities are not added to it.

### The food list

The list is on your computer, so looking something up sends nothing. It has everyday foods, cooked and ready-made foods such as crumbed chicken, pies and wraps, South African dishes such as bunny chow, bobotie and samp and beans, and packaged products sold in South Africa. **Woolworths**, **Checkers** and **Pick n Pay** show only that shop's products. The list has many more from Woolworths than from the other two.

The products come from [Open Food Facts](https://world.openfoodfacts.org), where volunteers copy them from labels, and not from the shops. The everyday foods come from the American [USDA FoodData Central](https://fdc.nal.usda.gov), and the dishes are worked out from typical home recipes. Treat all of them as good estimates: the label on the packet is always right.

No free list has measured air-fried food. Names such as "Chicken quarter, air fried or roasted" use the oven-baked numbers, so add any oil you brushed on.

Something missing? Press **+ Add my own** and copy the numbers from its label, in kcal or kJ. It is saved under **My foods** and comes first when you search.

## Activities and data

![The Activities and data tab for a riding day](images/day-details.png)

This tab lists the day's activities, which readings were captured, and what you ate or logged on the phone.

Gym workouts show each exercise and set. A workout from Hevy is joined to the session your watch recorded at the same time, so you see heart rate and sets together:

![A gym session with its exercises and sets](images/day-gym.png)

## Route maps

![A route coloured by heart rate, with four focus areas](images/route-map.png)

Activities with GPS are drawn on the **Map** tab, coloured by heart rate. Black circles show the distance in kilometres and arrows show the direction.

The numbered boxes are **focus areas**: stretches that stand out from the rest of the same activity, such as high effort at low speed, or lost pace. They are worked out on your computer. Click a box to zoom to its stretch, and again to go back.

**Street map** downloads map images from OpenStreetMap, which reveals the area you are looking at to its servers. The route itself is not sent. Untick it to stay offline.

## Journal

![Journal with misspelled words underlined, a live preview and spelling suggestions](images/journal.png)

Write on the left and see the result on the right. The buttons add Markdown formatting, and **Give me a prompt** suggests something to write about. Rate how you felt before and after, from 1 to 5, to see over time whether writing helps.

Mistakes are underlined where you wrote them, red for spelling and amber for grammar, shortly after you stop typing. Suggestions are listed under the text. Click one to use it, or choose **Ignore** or **Add to dictionary**. Click the word in the list to go to it in your text. Nothing is changed unless you click a suggestion.

> **Spelling works in English without setting anything up.** British, South African and US English come with the app, and it follows your computer's region. Most Linux desktops have their own dictionaries, which are used first. On a computer set to another language, or in 0.4.0 and earlier on a Mac or Windows, [only grammar may be checked](TROUBLESHOOTING.md#the-journal-only-checks-grammar).

You can export one day, every journal, or a folder of them, or copy the text. Entries are plain Markdown files in the archive.

## Medical records

![A medical report with the values read from it](images/medical-records.png)

**Upload report** copies a PDF, text or Markdown file into the archive and reads its values on your computer. Check them against the original, because they are read automatically. A scanned or photographed report is kept, but its values cannot be read.

## Monthly summary

![A monthly summary with areas to improve](images/monthly-summary.png)

**Write a summary** asks your [AI service](SETTINGS.md#ai) to look back over the month and suggest areas to improve. It is only written when you press the button, because it also sends values from up to five related medical reports. The app tells you when the month has changed since.

## Health timeline

![Health timeline with every reading on one time axis](images/health-timeline.png)

Activity, heart rate, stress, steps, intensity, calories eaten and journal minutes on one time axis, for 30 days, 90 days, a year or everything.

The dots mark days worth a look: amber for something to work on, such as a jump in training load, and green for something going well. Click a dot or a list item to see that day on every track. Days that were never imported are left empty, not counted as rest.

## Sleep and overnight recovery

![Overnight readings, training times and rest rhythm](images/sleep-and-recovery.png)

The Forerunner 55's own files hold awake markers but no sleep length or stages, so this section shows only what the watch measured: overnight heart rate, breathing and stress, when you train, and how many of the last 28 days had an activity.

Sleep length and stages come from the phone app, and are shown on the scorecard.

## Trends

![Totals and charts for the whole archive](images/trends.png)

Totals and charts for your whole history. Press a total to list the days or activities behind it.

## The phone app

![The phone app's Training and Food tabs](images/phone-app.png)

The Android app, **HM Gym**, logs gym workouts, food and drink, and passes on your sleep. It sends them straight to your computer over your own network. See [the phone app's guide](../android/README.md).

## Principles

- **Yours.** Everything is an ordinary file in a folder you choose, readable without this app.
- **Only what was recorded.** Gaps are shown as gaps, never filled with a guess.
- **Not medical.** Observations describe your data. They are not diagnoses.
- **Private by default.** These are the only things that leave your computer:

| What | Where it goes | When |
|---|---|---|
| Daily totals | The AI service you choose | Only if you set up AI |
| Values from medical reports | The AI service you choose | Only when you ask for a monthly summary |
| Daily totals | Anthropic | Only when you ask Claude Desktop about them |
| A copy of the archive | Your backup folder | Only if you turn on backup |
| Your Hevy key | Hevy | Only if you set up Hevy |
| The map area you look at | OpenStreetMap | When **Street map** is ticked |
| A check for a new version | GitHub | When the app starts and every six hours |
