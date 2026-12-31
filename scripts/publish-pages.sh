#!/usr/bin/env bash
# Publishes the website and the apt repository, which share one address (GitHub Pages, branch gh-pages).
#
#   scripts/publish-pages.sh <git-address> <website-folder> [<apt-folder>]
#
# With an apt folder (a release) both are replaced. Without one, the apt files already published are kept exactly as they are.
# The branch holds a single commit, because every version's packages would otherwise stay in its history.
set -euo pipefail

REMOTE="${1:?usage: publish-pages.sh <git-address> <website-folder> [<apt-folder>]}"
SITE="$(cd "${2:?usage: publish-pages.sh <git-address> <website-folder> [<apt-folder>]}" && pwd)"
APT="${3:-}"; [ -z "$APT" ] || APT="$(cd "$APT" && pwd)"
NEEDED=(InRelease Release Release.gpg Packages Packages.gz healthmonitor.asc)
test -f "$SITE/index.html" || { echo "There is no website in $SITE" >&2; exit 1; }

is_apt() { case "$1" in InRelease|Release|Release.gpg|Packages|Packages.gz|healthmonitor.asc|*.deb) return 0;; *) return 1;; esac; }

# A release and a change to the guides can publish at the same moment. The later one starts again from what the first left.
for attempt in 1 2 3; do
  work="$(mktemp -d)"
  git clone -q --depth 1 --branch gh-pages "$REMOTE" "$work/old"
  old="$(git -C "$work/old" rev-parse HEAD)"
  mkdir "$work/new"
  cp -R "$SITE/." "$work/new/"
  from="${APT:-$work/old}"
  for path in "$from"/*; do
    name="$(basename "$path")"
    is_apt "$name" || continue
    if [ -e "$SITE/$name" ]; then echo "The website may not contain $name, which belongs to apt" >&2; exit 1; fi
    cp "$path" "$work/new/"
  done
  for name in "${NEEDED[@]}"; do
    [ -s "$work/new/$name" ] || { echo "$name is missing, so apt would stop working. Nothing was published." >&2; exit 1; }
  done
  # Every package the index lists must be there, with the right contents.
  (cd "$work/new" && awk '/^Filename:/{f=$2} /^SHA256:/{print $2 "  " f}' Packages > "$work/sums" && test -s "$work/sums" && sha256sum --quiet -c "$work/sums") \
    || { echo "The apt packages do not match their index. Nothing was published." >&2; exit 1; }
  cd "$work/new"
  git init -q -b gh-pages
  git config user.name "github-actions"; git config user.email "github-actions@users.noreply.github.com"
  git add -A
  git commit -q -m "${MESSAGE:-website and apt repository}"
  if git push -q --force-with-lease="gh-pages:$old" "$REMOTE" gh-pages; then echo "Published"; exit 0; fi
  echo "Something else was published meanwhile (attempt $attempt)" >&2
  cd "$SITE"
done
exit 1
