#!/usr/bin/env python3
"""Builds the website from the README, the guides and the list of GitHub releases.

    gh api repos/Ashworx-Global/HealthMonitor/releases > releases.json
    python3 site/build.py releases.json <output-folder>

The guides are the source: change those, not the pages. A link or picture that leads nowhere stops the build.
"""
import datetime
import html
import json
import math
import posixpath
import re
import shutil
import struct
import sys
from pathlib import Path

from markdown_it import MarkdownIt

ROOT = Path(__file__).resolve().parent.parent
REPO = "https://github.com/Ashworx-Global/HealthMonitor"
SITE = "https://ashworx-global.github.io/HealthMonitor/"
IMAGES = "docs/images"

# page: (name in the menu, title, source file, first and last README section it covers)
PAGES = {
    "features.html": ("Tour", "Feature tour", "docs/FEATURES.md", None),
    "install.html": ("Install", "Install", "README.md", ("Install", "Install")),
    "guide.html": ("Using it", "Using Health Monitor", "README.md", ("Getting your data in", "The archive")),
    "settings.html": ("Settings", "Settings", "docs/SETTINGS.md", None),
    "phone.html": ("Phone app", "The phone app", "android/README.md", None),
    "troubleshooting.html": ("Troubleshooting", "Troubleshooting", "docs/TROUBLESHOOTING.md", None),
}

# What each release file is for: (system, name, file name ending). A file a release does not have is left out.
DOWNLOADS = [
    ("mac", "macOS", "Intel and Apple silicon, macOS 12 or later", "-osx-universal.dmg"),
    ("windows", "Windows", "64-bit Intel or AMD", "-win-x64.zip"),
    ("windows-arm", "Windows on ARM", "64-bit ARM", "-win-arm64.zip"),
    ("linux", "Linux", "64-bit Intel or AMD, zip", "-linux-x64.zip"),
    ("linux-arm", "Linux on ARM", "64-bit ARM, zip", "-linux-arm64.zip"),
    ("deb", "Debian, Ubuntu, Mint", "64-bit Intel or AMD, one .deb file", "_amd64.deb"),
    ("deb-arm", "Debian, Ubuntu, Mint on ARM", "64-bit ARM, one .deb file", "_arm64.deb"),
    ("android", "Android", "The phone app, Android 8 or later", ".apk"),
]


def read(path):
    return (ROOT / path).read_text(encoding="utf-8-sig").replace("\r\n", "\n")


def slug(heading):
    """The anchor GitHub gives a heading."""
    text = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", heading).strip().lower()
    return re.sub(r"[^\w\- ]", "", text).replace(" ", "-")


def sections(markdown):
    """Splits a file at its '## ' headings: [(heading or None, text)]. Headings inside code are not headings."""
    parts, heading, lines, code = [], None, [], False
    for line in markdown.split("\n"):
        if line.lstrip().startswith("```"):
            code = not code
        if line.startswith("## ") and not code:
            parts.append((heading, "\n".join(lines)))
            heading, lines = line[3:].strip(), []
        lines.append(line)
    return parts + [(heading, "\n".join(lines))]


def page_markdown(page):
    _, _, source, span = PAGES[page]
    text = read(source)
    if span is None:
        text = re.sub(r"\A# .+\n", "", text)  # the page has its own title and list of contents
        return re.sub(r"\n(- \[[^\]]+\]\(#[^\n]+\n){3,}", "\n", text, count=1)
    parts = sections(text)
    names = [name for name, _ in parts]
    for name in span:
        if name not in names:
            sys.exit(f"README.md has no section called {name!r}. Update PAGES in site/build.py.")
    chosen = parts[names.index(span[0]):names.index(span[1]) + 1]
    if span[0] == span[1]:  # one section: its heading is the page's title, so the ones below move up
        body = re.sub(r"\A## .+\n", "", chosen[0][1])
        return re.sub(r"^###", "##", body, flags=re.M)
    return "\n".join(body for _, body in chosen)


def anchors(markdown):
    return {slug(h) for h in re.findall(r"^#{2,4} (.+)$", markdown, re.M)}


def link(url, source, where):
    """Turns a link in a Markdown file into one that works on the website."""
    if re.match(r"[a-z]+:", url):
        return url
    path, _, anchor = url.partition("#")
    target = posixpath.normpath(posixpath.join(posixpath.dirname(source), path)) if path else source
    if not (ROOT / target).exists():
        sys.exit(f"{source}: {url} does not exist")
    if target.startswith(IMAGES + "/"):
        return "images/" + target[len(IMAGES) + 1:]
    for page, (_, _, page_source, span) in PAGES.items():
        if page_source != target:
            continue
        if not anchor and span is None:
            return page
        if anchor in where[page]:
            return f"{page}#{anchor}"
    if any(p[2] == target and p[3] is None for p in PAGES.values()):
        sys.exit(f"{source}: {url} leads to a heading that does not exist")
    return f"{REPO}/blob/main/{target}" + (f"#{anchor}" if anchor else "")


def image_size(name):
    data = (ROOT / IMAGES / name).read_bytes()[:24]
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        sys.exit(f"{name} is not a PNG picture")
    return struct.unpack(">II", data[16:24])


def picture(name, alt, eager=False):
    width, height = image_size(name)
    return f'<img src="images/{name}" alt="{html.escape(alt)}" width="{width}" height="{height}"' + ("" if eager else ' loading="lazy"') + ">"


def render(markdown, source, where):
    """Markdown to HTML, with GitHub's anchors, working links, and picture sizes so the page does not jump."""
    contents = []

    def heading(match):
        level, inner = match.group(1), match.group(2)
        text = html.unescape(re.sub(r"<[^>]+>", "", inner))
        if level == "2":
            contents.append((slug(text), text))
        return f'<h{level} id="{slug(text)}">{inner}</h{level}>'

    def image(match):
        tag = match.group(0)
        url = re.search(r'src="([^"]+)"', tag).group(1)
        name = link(url, source, where)[len("images/"):]
        alt = html.unescape((re.search(r'alt="([^"]*)"', tag) or [None, ""])[1])
        width, _ = image_size(name)
        return f'<a class="shot" href="images/{name}" style="--w:{round(width / 1.5)}px">{picture(name, alt)}</a>'

    out = MarkdownIt("commonmark", {"html": True}).enable("table").render(markdown)
    out = re.sub(r"<h([2-4])>(.*?)</h\1>", heading, out)
    out = re.sub(r'<a href="([^"]+)"', lambda m: f'<a href="{html.escape(link(html.unescape(m.group(1)), source, where))}"', out)
    out = re.sub(r"<img [^>]*>", image, out)
    out = out.replace("<table>", '<div class="table"><table>').replace("</table>", "</table></div>")
    return out, contents


def day_trace():
    """An example day: heart rate every five minutes, as an SVG path in a 1440 by 200 box. Made up, and always the same."""
    points = []
    for minute in range(0, 1441, 5):
        h = minute / 60
        wave = math.sin(minute / 37) * 3 + math.sin(minute / 11.3) * 2.2 + math.sin(minute / 5.1) * 1.4
        if h < 5.8:
            rate = 54 + wave * 0.5
        elif 6.25 <= h <= 7.15:
            rate = 141 + wave * 3
        elif h < 6.25:
            rate = 66 + wave
        elif h < 8:
            rate = 90 - (h - 7.15) * 14 + wave
        elif h < 22:
            rate = 75 + wave * 1.6 + (12 if 12.6 < h < 13.2 else 0) + (9 if 17.5 < h < 18.2 else 0) - (8 if 20.4 < h < 20.8 else 0)
        else:
            rate = 64 - (h - 22) * 4 + wave * 0.5
        points.append(f"{minute},{200 - (rate - 40) * 1.6:.1f}")
    return "M" + " L".join(points)


def releases(path):
    found = [r for r in json.loads(Path(path).read_text()) if not r["draft"] and not r["prerelease"]]
    if not found:
        sys.exit("There are no published releases to link to")
    return sorted(found, key=lambda r: r["published_at"], reverse=True)


def date(release):
    d = datetime.datetime.strptime(release["published_at"], "%Y-%m-%dT%H:%M:%SZ")
    return f"{d.day} {d:%B %Y}"


def files(release):
    """[(system, name, detail, address, size)] for the files a release has."""
    result = []
    for system, name, detail, ending in DOWNLOADS:
        for asset in release["assets"]:
            if asset["name"].endswith(ending):
                result.append((system, name, detail, asset["browser_download_url"], f"{asset['size'] / 1e6:.0f} MB"))
    return result


def layout(page, title, body, description, version, extra=""):
    menu = "".join(f'<a href="{p}"{" aria-current=page" if p == page else ""}>{name}</a>' for p, (name, *_) in PAGES.items())
    full = "Health Monitor" if page == "index.html" else f"{title} – Health Monitor"
    e = html.escape
    return f"""<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{e(full)}</title>
<meta name="description" content="{e(description)}">
<meta name="color-scheme" content="light dark">
<meta property="og:title" content="{e(full)}">
<meta property="og:description" content="{e(description)}">
<meta property="og:image" content="{SITE}images/dashboard.png">
<meta property="og:url" content="{SITE}{'' if page == 'index.html' else page}">
<link rel="icon" href="icon.png">
<link rel="stylesheet" href="style.css">
</head>
<body>
<a class="skip" href="#main">Skip to the content</a>
<header class="top"><div class="wrap">
<a class="brand" href="index.html"><img src="icon.png" alt="" width="32" height="32">Health Monitor</a>
<nav aria-label="Main">{menu}<a href="{REPO}">GitHub</a></nav>
</div></header>
<main id="main">
{body}
</main>
<footer><div class="wrap">
<p>Health Monitor describes your data. It is not a medical device, and nothing in it is medical advice.</p>
<p><a href="{REPO}/releases/latest">Version {e(version)}</a> <a href="versions.html">All versions</a> <a href="{REPO}/issues">Report a problem</a> <a href="{REPO}">Source code</a></p>
</div></footer>
{extra}</body>
</html>
"""


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    published, out = releases(sys.argv[1]), Path(sys.argv[2])
    latest = published[0]
    version = latest["tag_name"].lstrip("v")
    out.mkdir(parents=True, exist_ok=True)
    if any(out.iterdir()):
        sys.exit(f"{out} is not empty")
    e = html.escape

    markdown = {page: page_markdown(page) for page in PAGES}
    where = {page: anchors(text) for page, text in markdown.items()}

    for page, (_, title, source, _) in PAGES.items():
        body, contents = render(markdown[page], source, where)
        toc = "".join(f'<li><a href="#{a}">{e(t)}</a></li>' for a, t in contents)
        guide = f"""<div class="wrap guide">
<aside><details open><summary>On this page</summary><ul>{toc}</ul></details></aside>
<article><h1>{e(title)}</h1>
{body}
<p class="edit"><a href="{REPO}/edit/main/{source}">Suggest a change to this page</a></p></article>
</div>"""
        # On a phone the contents list starts closed, so the guide itself comes first.
        closer = "<script>if (matchMedia('(max-width: 899px)').matches) document.querySelector('aside details').open = false</script>\n"
        (out / page).write_text(layout(page, title, guide, f"{title}: a guide to Health Monitor.", version, closer), encoding="utf-8")

    rows = "".join(
        f'<section><h2 id="{e(r["tag_name"])}">{e(r["tag_name"].lstrip("v"))}</h2><p>Released {date(r)}. <a href="{e(r["html_url"])}">What changed</a></p><ul class="files">'
        + "".join(f'<li><a href="{e(u)}">{e(n)}</a> <span>{e(d)}, {s}</span></li>' for _, n, d, u, s in files(r)) + "</ul></section>"
        for r in published)
    (out / "versions.html").write_text(layout("versions.html", "All versions", f'<div class="wrap versions"><h1>All versions</h1><p class="lede">Installed copies update themselves, so you only need these to install for the first time or on another computer.</p>{rows}</div>', "Every version of Health Monitor.", version), encoding="utf-8")

    # The front page takes its introduction and its privacy table from the README and the tour, so they cannot disagree.
    intro = next(p for p in read("README.md").split("\n\n")[1:] if p.strip())
    principles = dict(sections(read("docs/FEATURES.md")))["Principles"]
    table = re.search(r"^\|.+?(?=\n\n|\Z)", principles, re.M | re.S)
    if not table:
        sys.exit("docs/FEATURES.md: the table of what leaves the computer is missing from Principles")
    values = {
        "INTRO": render(intro, "README.md", where)[0],
        "PRIVACY": render(table.group(0), "docs/FEATURES.md", where)[0],
        "VERSION": e(version), "DATE": date(latest), "TRACE": day_trace(), "REPO": REPO,
        "DOWNLOADS": "".join(f'<li data-system="{k}"><a href="{e(u)}"><strong>{e(n)}</strong><span>{e(d)}</span><span class="size">{s}</span></a></li>' for k, n, d, u, s in files(latest)),
    }
    front = (ROOT / "site/index.html").read_text(encoding="utf-8")
    front = re.sub(r"\{\{image ([\w.-]+) \"([^\"]+)\"\}\}", lambda m: picture(m.group(1), m.group(2)), front)
    front = re.sub(r"\{\{([A-Z]+)\}\}", lambda m: values[m.group(1)], front)
    for page in re.findall(r'href="([\w-]+\.html)', front):
        if page not in PAGES and page != "versions.html":
            sys.exit(f"site/index.html links to {page}, which does not exist")
    script = (ROOT / "site/download.js").read_text(encoding="utf-8")
    summary = html.unescape(re.sub(r"<[^>]+>", "", values["INTRO"])).strip().split(". ")[0] + "."
    (out / "index.html").write_text(layout("index.html", "Health Monitor", front, summary, version, f"<script>{script}</script>\n"), encoding="utf-8")

    shutil.copytree(ROOT / IMAGES, out / "images")
    shutil.copy(ROOT / "build/icon.png", out / "icon.png")
    shutil.copy(ROOT / "site/style.css", out / "style.css")
    (out / ".nojekyll").touch()
    print(f"Built {len(PAGES) + 2} pages for version {version}")


if __name__ == "__main__":
    main()
