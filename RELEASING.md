# Releasing Health Monitor

One version number, in the `VERSION` file. The desktop app, the phone app and the release tag all use it.

## Publish a new version

1. Change `VERSION` (for example `0.3.0`) and commit it.
2. Tag and push: `git tag v0.3.0 && git push origin main v0.3.0`.
3. The **Release** workflow runs the checks, builds the phone app, builds the desktop app for Linux, Windows and macOS
   (x64 and arm64), bundles the phone app into each, and publishes a GitHub release with `SHA256SUMS.txt`.

Running desktop apps look for a newer release at start-up and every six hours, download their own platform's package,
verify it against `SHA256SUMS.txt`, replace their files and restart. Their data (the archive) lives elsewhere and is never touched.
Paired phones are then offered the bundled phone app the next time they sync.

The tag must equal `v` plus the contents of `VERSION`; the workflow refuses to run otherwise.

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

## Notes

- Builds are not code-signed for Windows or macOS. Updates the app downloads itself are not flagged by either system, but a
  zip downloaded through a browser may show a SmartScreen or Gatekeeper warning the first time.
- A copy run from source (no `release.json` beside it) never updates itself.
- The app needs write access to its own folder to update. Install it somewhere your user can write (not `C:\Program Files`).
