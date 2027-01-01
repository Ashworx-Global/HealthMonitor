#!/usr/bin/env bash
# Builds a signed, flat apt repository from a folder of .deb files.
#
#   GPG_KEY_ID=<key id or email> scripts/build-apt-repo.sh <folder-with-debs> <output-folder>
#
# The signing key must already be in the gpg keyring. scripts/publish-pages.sh publishes the folder
# it produces, together with the website.
set -euo pipefail

DEBS="${1:?usage: build-apt-repo.sh <folder-with-debs> <output-folder>}"
OUT="${2:?usage: build-apt-repo.sh <folder-with-debs> <output-folder>}"
KEY="${GPG_KEY_ID:?set GPG_KEY_ID to the signing key}"
mkdir -p "$OUT"; OUT="$(cd "$OUT" && pwd)"

cp "$DEBS"/*.deb "$OUT/"
cd "$OUT"
apt-ftparchive packages . > Packages
gzip -9 -k -f Packages
apt-ftparchive release . > Release
gpg --batch --yes --local-user "$KEY" --clearsign -o InRelease Release
gpg --batch --yes --local-user "$KEY" --armor --detach-sign -o Release.gpg Release
gpg --batch --yes --armor --export "$KEY" > healthmonitor.asc
ls
