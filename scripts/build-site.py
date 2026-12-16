#!/usr/bin/env python3
# NOTE: Keep in Python stdlib (do not migrate to single-file .cs): preserves backward compatibility
# for consumers/environments without .NET 10 SDK and avoids cold-start compile overhead.
"""Builds the site for GitHub Pages: build-site.py <out folder>

The site is the repository's files as they are, with index.html completed from version.json, the one source
of the release notes:

- the "What's new" list gets the released versions written into it, in English, so a reader without
  JavaScript - a bot, a search engine - sees them; the notes of every language go next to it as JSON, and
  site/releases.js reads them from there instead of asking for version.json, so nothing moves while the page
  loads;
- if version.json also carries pre-release entries with a headline (any version with "-", e.g.
  4.0.0-beta.1 on trunk), they stay in the list and #release-notes in their version.json order with an
  inline Preview (trunk) chip, while JSON-LD stays on the latest released version;
- a JSON-LD SoftwareApplication names the latest release and its notes.

A pre-release version stays out of JSON-LD (CONTRIBUTING.md). The build stops on a version.json it cannot
read, on no released version, and on a released version without a headline, so the site keeps its last good
build.
"""
import html
import json
import os
import shutil
import subprocess
import sys

LIST = '<div class="releases__list" tabindex="0" aria-label="Versions"></div>'
LD_END = "</script>"
SITE = "https://dotskit.sawking.tech/"
TRUNK_NOTES_URL = "https://github.com/sawking-tech/DotNetSolutionKit/blob/trunk/version.json"


def fail(message):
    print(f"::error::{message}")
    sys.exit(1)


def released(notes):
    out = {version: note for version, note in notes.items() if "-" not in version}
    if not out:
        fail("version.json has no released version")
    for version, note in out.items():
        if not (note.get("headline") or "").strip():
            fail(f"version.json: {version} has no headline")
    return out


def visible_notes(notes):
    return {
        version: note
        for version, note in notes.items()
        if "-" not in version or (note.get("headline") or "").strip()
    }


def item(version, note):
    points = "".join(f"<li>{html.escape(p)}</li>" for p in note.get("highlights", []))
    chip = (f'<a class="tag tag--wait releases__preview-tag" href="{TRUNK_NOTES_URL}">Preview (trunk)</a>'
            if "-" in version else "")
    return (f'<div class="releases__item" data-version="{html.escape(version)}">'
            f'<p class="releases__headline"><span class="releases__version">v{html.escape(version)}</span>{chip} '
            f'{html.escape(note["headline"])}</p>' + (f"<ul>{points}</ul>" if points else "") + "</div>")


def application(version, note):
    text = " ".join([note["headline"], *note.get("highlights", [])])
    return {
        "@context": "https://schema.org",
        "@type": "SoftwareApplication",
        "name": "DotNetSolutionKit",
        "url": SITE,
        "applicationCategory": "DeveloperApplication",
        "operatingSystem": "Windows, macOS, Linux",
        "softwareVersion": version,
        "releaseNotes": text,
        "downloadUrl": f"https://www.nuget.org/packages/SawKing.DotsKit.Template/{version}",
        "offers": {"@type": "Offer", "price": "0", "priceCurrency": "USD"},
    }


def main():
    if len(sys.argv) != 2:
        fail("usage: build-site.py <out folder>")
    out = sys.argv[1]

    try:
        all_notes = json.load(open("version.json", encoding="utf-8"))["releaseNotes"]
    except (OSError, ValueError, KeyError) as e:
        fail(f"version.json cannot be read: {e}")
    notes = released(all_notes)
    visible = visible_notes(all_notes)
    previews = [v for v in visible if "-" in v]
    latest = next(iter(notes))

    # the repository's files, as the Pages branch serves them
    files = subprocess.run(["git", "ls-files", "-z"], check=True, capture_output=True).stdout.decode().split("\0")
    shutil.rmtree(out, ignore_errors=True)
    for name in filter(None, files):
        target = os.path.join(out, name)
        os.makedirs(os.path.dirname(target) or out, exist_ok=True)
        shutil.copy2(name, target)

    page_path = os.path.join(out, "index.html")
    page = open(page_path, encoding="utf-8").read()
    if page.count(LIST) != 1:
        fail("index.html: the empty releases list is not there once")
    data = json.dumps(visible, ensure_ascii=False).replace("</", "<\\/")
    page = page.replace(LIST, LIST[:-len("</div>")] + "".join(item(v, n) for v, n in visible.items()) + "</div>\n"
                        + f'        <script type="application/json" id="release-notes">{data}</script>')

    ld = page.find('<script type="application/ld+json">')
    if ld < 0:
        fail("index.html: no JSON-LD to put the release beside")
    end = page.index(LD_END, ld) + len(LD_END)
    software = json.dumps(application(latest, notes[latest]), ensure_ascii=False, indent=2).replace("</", "<\\/")
    page = page[:end] + f'\n<script type="application/ld+json">\n{software}\n</script>' + page[end:]

    open(page_path, "w", encoding="utf-8", newline="\n").write(page)
    suffix = f", preview {', '.join(previews)}" if previews else ""
    print(f"Built {out}: {len(notes)} released versions, the latest {latest}{suffix}")


if __name__ == "__main__":
    main()
