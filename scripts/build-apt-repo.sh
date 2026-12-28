#!/usr/bin/env bash
# Builds a signed, flat apt repository from a folder of .deb files.
#
#   GPG_KEY_ID=<key id or email> scripts/build-apt-repo.sh <folder-with-debs> <output-folder>
#
# The signing key must already be in the gpg keyring. The folder it produces is what gets published (GitHub Pages).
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
touch .nojekyll
cat > index.html <<'HTML'
<!doctype html><meta charset="utf-8"><title>Health Monitor apt repository</title>
<body style="font-family:sans-serif;max-width:46em;margin:2em auto;padding:0 1em">
<h1>Health Monitor apt repository</h1>
<p>Debian, Ubuntu and Linux Mint, 64-bit Intel/AMD and ARM. Install once:</p>
<pre>sudo install -d -m 0755 /etc/apt/keyrings
curl -fsSL https://ashworx-global.github.io/HealthMonitor/healthmonitor.asc | sudo tee /etc/apt/keyrings/healthmonitor.asc &gt;/dev/null
echo "deb [signed-by=/etc/apt/keyrings/healthmonitor.asc] https://ashworx-global.github.io/HealthMonitor ./" | sudo tee /etc/apt/sources.list.d/healthmonitor.list
sudo apt update &amp;&amp; sudo apt install healthmonitor</pre>
<p>After that, <code>sudo apt update &amp;&amp; sudo apt upgrade</code> brings new versions.</p>
</body>
HTML
ls
