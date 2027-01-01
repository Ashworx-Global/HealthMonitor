# Settings

Open them with **Settings** at the top of the window. The pictures show version 0.4.0 with example values.

- [General](#general)
- [AI](#ai)
- [Google Drive backup](#google-drive-backup)
- [Hevy](#hevy)
- [Goals and badges](#goals-and-badges)
- [Phone companion](#phone-companion)
- [About and updates](#about-and-updates)

## General

![General settings: theme, archive folder, time zone and watch folder](images/settings-general.png)

| Setting | What it does |
|---|---|
| Appearance | Dark, light, or the same as your computer |
| Archive folder | Where your data is kept. A new folder is used after a restart, and your days are **not** moved: copy the contents of the old folder first |
| Time zone | Decides which day a reading belongs to, for what is imported from now on |
| Watch folder | Only needed when the watch is not found by itself |

Scroll down for the rest:

![Reading archived files again, and running in the background](images/settings-background.png)

| Setting | What it does |
|---|---|
| Read archived watch files again | Adds what this version can read from your saved files and an older one could not. Nothing is removed |
| Keep running when the window is closed | Stays in the menu bar or system tray, so the phone and watch can sync at any time |
| Start when I log in | Opens the app by itself |

## AI

Optional. It adds a short comment to new days, and to a day or month when you ask.

![AI settings filled in for OpenRouter](images/settings-ai.png)

The grey text in empty boxes is only an example. You have to fill the boxes in:

1. **Get a key** from your AI service, for example [OpenRouter](https://openrouter.ai/keys).
2. **Put the key in an environment variable.** It never goes in the app.
   - macOS: add `export OPENROUTER_API_KEY="your key"` to the file `~/.zprofile`.
   - Linux: add the same line to `~/.profile`. If the app does not find it, log out and in.
   - Windows: use *Edit environment variables for your account*, then restart the app.
3. **Enter the address** of the service:

   | Service | Address |
   |---|---|
   | OpenRouter | `https://openrouter.ai/api/v1/chat/completions` |
   | OpenAI | `https://api.openai.com/v1/chat/completions` |
   | Groq | `https://api.groq.com/openai/v1/chat/completions` |

   Any other OpenAI-compatible service works too, if its address starts with `https://`.
4. **Enter the variable's name**, such as `OPENROUTER_API_KEY`, not the key.
5. **Choose a model.** **Get the list** asks the service which it has, with free ones first. On OpenRouter a model looks like `openai/gpt-4o-mini`.
6. Press **Save**, then try **Ask AI about this day** on any day.

**Turn off** stops it. [What is sent, and what never is](../README.md#what-is-sent).

### Claude Desktop

![The Add to Claude Desktop button](images/settings-claude.png)

**Add to Claude Desktop** lets you ask [Claude](https://claude.ai/download) about your archive. It needs no address or key. Confirm the install in Claude, then ask, for example, *"Compare my last two weeks in Health Monitor"*.

## Google Drive backup

![Backup folder and automatic backup](images/settings-backup.png)

1. Install [Google Drive for desktop](https://www.google.com/drive/download/) and sign in.
2. Press the button with your account's name, or **Browse…** to use any other folder.
3. Tick **Back up automatically** and press **Save**. **Back up now** makes a copy straight away.

The copy is **not encrypted** and holds everything, including your journal and medical reports. API keys are not in it. [More about backup and restoring](../README.md#google-drive-backup).

## Hevy

![Hevy settings: API key, variable, or a folder of exports](images/settings-hevy.png)

Use one of these:

- **API key**, with Hevy Pro. Paste it, or enter the name of an environment variable that holds it, and press **Save and sync now**.
- **Exports**, with any account. Press **Import a CSV file…** once, or choose a folder that is checked every minute.

**Read everything again** reads your whole Hevy history again. Nothing is added twice. [More about Hevy](../README.md#hevy-gym-log).

## Goals and badges

![Daily goals and how badges work](images/settings-goals.png)

Your own targets for each day. Set one to 0 to switch it off. Calories are a budget to stay within, and off until you enter a number. [How badges work](FEATURES.md#badges).

## Phone companion

![Pairing a phone with a six-digit code](images/settings-phone-pairing.png)

Press **Pair a phone** and enter the code in the phone app. A code works once, for five minutes. The box at the top shows this computer's address, in case the phone does not find it by itself. Paired phones are listed below, where you can also remove one.

**Install on a phone over USB** puts the app on a phone connected by cable. [The phone app's guide](../android/README.md) explains all the steps.

### Quick add

![The drinks and foods the phone offers](images/settings-quick-add.png)

These are the one-tap buttons on the phone. Press **Drink** to switch between drink and food. Give an item its calories to have it counted. Adding a name that is already there adds another serving to it. You can also send something you ate here from the [Food tab](FEATURES.md#food): press **Change** beside it, then **Put on phone**. The phone gets changes the next time it syncs.

### Meal combos

![A meal that logs three items at once](images/settings-meal-combos.png)

One tap logs every item in the meal. Type the items with commas between them, with calories if you like: `apple=95, tomato=22, lettuce=5`.

## About and updates

![The version, and checking for updates](images/settings-about.png)

Shows your version and looks for a newer one. Turn off **Install new versions automatically** to be asked first. A copy installed with apt is updated by apt. [More about updates](../README.md#updates).
