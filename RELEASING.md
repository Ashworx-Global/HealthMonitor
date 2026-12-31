# Releasing Health Monitor

One version number, in the `VERSION` file. The desktop app, the phone app and the release tag all use it.

## Publish a new version

1. Change `VERSION` (for example `0.3.0`) and commit it.
2. Tag and push: `git tag v0.3.0 && git push origin main v0.3.0`.
3. The **Release** workflow runs the checks, builds the phone app, builds the desktop app for Linux and Windows
   (x64 and arm64) and macOS (one app for both), bundles the phone app into each, and publishes a GitHub release with `SHA256SUMS.txt`.

Running desktop apps look for a newer release at start-up and every six hours, download their own platform's package,
verify it against `SHA256SUMS.txt`, replace their files and restart. Their data (the archive) lives elsewhere and is never touched.
Paired phones are then offered the bundled phone app the next time they sync.

The tag must equal `v` plus the contents of `VERSION`; the workflow refuses to run otherwise.

## Try a phone app change without a release

Push a change under `android/` to any branch. The **Android test build** workflow runs the phone app's tests and builds it with the
release key. Download the zip from the run's page on GitHub (Actions, *Android test build*, Artifacts; kept for 14 days), unzip it and
open `app-release.apk` on the phone. It installs over the current app and keeps its data, as long as its build number (the number of
commits) is not lower than the installed one's. **Run workflow** starts it by hand.

## The Mac app

`scripts/package-mac.sh <output-folder>` (on a Mac) makes two files: `HealthMonitor-<version>-osx-universal.dmg`, which people install
from, and `HealthMonitor-<version>-osx-universal.zip`, which installed copies download to update themselves. A release needs both.

`scripts/test-mac-update.sh` installs an old copy, lets it update itself from a local test server and checks the result, without using
your own data. The **Mac test build** workflow runs it on Apple silicon when the packaging or updater changes, and keeps a disk image
to try for 14 days. Releases do not run it, so check that workflow passed before tagging.

## One-time setup: the phone signing key

Android only installs an update that is signed with the same key as the installed app. Create a key once, keep it safe,
and give the workflow a copy as repository secrets:

| Secret | Contents |
|---|---|
| `ANDROID_KEYSTORE_BASE64` | the keystore file, base64 encoded (`base64 -w0 companion.keystore`) |
| `ANDROID_KEYSTORE_PASSWORD` | its store password |
| `ANDROID_KEY_ALIAS` | the key alias |
| `ANDROID_KEY_PASSWORD` | the key password |

Losing the key means phones must uninstall the app before a differently signed one installs.
Builds on your own machine are signed with the local debug key unless you set the `ANDROID_KEYSTORE_*` variables.

## Installing with apt (Debian, Ubuntu, Linux Mint)

Each release also builds `.deb` packages (amd64, arm64), attaches them to the release, and publishes a signed apt
repository at https://ashworx-global.github.io/HealthMonitor/ (the `gh-pages` branch, newest version only). The [website](#the-website) is published to the same branch.

```bash
sudo install -d -m 0755 /etc/apt/keyrings
curl -fsSL https://ashworx-global.github.io/HealthMonitor/healthmonitor.asc | sudo tee /etc/apt/keyrings/healthmonitor.asc >/dev/null
echo "deb [signed-by=/etc/apt/keyrings/healthmonitor.asc] https://ashworx-global.github.io/HealthMonitor ./" | sudo tee /etc/apt/sources.list.d/healthmonitor.list
sudo apt update && sudo apt install healthmonitor
```

Then `sudo apt update && sudo apt upgrade` updates it. An apt-installed copy does not replace itself; it tells you to use apt.
A single file works too: `sudo apt install ./healthmonitor_<version>_amd64.deb`.

The repository is signed with the key in the `APT_GPG_PRIVATE_KEY` secret (base64 of the exported secret key, no passphrase).
If it is lost, make a new key, update the secret, and anyone using the repository re-downloads `healthmonitor.asc`.
GitHub Pages must be set to serve the `gh-pages` branch (Settings, Pages).

## The website

https://ashworx-global.github.io/HealthMonitor/ is built by [`site/build.py`](site/build.py) from the README, the guides in
`docs/`, `android/README.md` and the list of GitHub releases. Nobody edits it by hand: change the guides, and the pages
follow. Only the front page has text of its own, in [`site/index.html`](site/index.html).

- **A release** publishes it with the new version and downloads.
- **A change to the guides on `main`** publishes it through the **Website** workflow, which can also be started by hand.
- **A pull request** only builds it. A link or picture that leads nowhere fails the build.

The website and the apt repository share the branch, so always publish with `scripts/publish-pages.sh`. It keeps the apt files
when only the website changes, and publishes nothing if they are missing or do not match their index.

To look at it on your computer:

```bash
python3 -m venv .venv && .venv/bin/pip install -r site/requirements.txt
gh api "repos/Ashworx-Global/HealthMonitor/releases?per_page=100" > releases.json
.venv/bin/python site/build.py releases.json website && open website/index.html
```

## Notes

- Builds are not code-signed for Windows or macOS. Updates the app downloads itself are not flagged by either system, but a
  copy downloaded through a browser is warned about or blocked the first time.
- The Mac app is signed "ad hoc", which Apple silicon requires but Gatekeeper does not trust. With an Apple Developer ID, set
  `MACOS_SIGN_IDENTITY` for `package-mac.sh`; notarisation (and the hardened runtime it needs) is not set up.
- A copy run from source (no `release.json` beside it) never updates itself.
- The app needs write access to its own folder to update. Install it somewhere your user can write (not `C:\Program Files`).
