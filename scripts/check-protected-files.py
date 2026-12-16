#!/usr/bin/env python3
# NOTE: Keep in Python stdlib (do not migrate to single-file .cs): preserves backward compatibility
# for consumers/environments without .NET 10 SDK and avoids cold-start compile overhead.
"""Checks the registry of files with a wide blast radius of the template (ADR-010).

    scripts/check-protected-files.py <template>

`.dotskit/protected-files.json` names every file whose merge reaches beyond its own path: a build import, a cascade,
the build graph, a file that executes. A file the template ships and the registry does not name is merged as an
ordinary file, and `--force` may take it whole - the break the ADR answers. This check fails on such a file, and on an
entry no shipped file answers to.

It reads the template's sources, so a file it ships is found before a solution is generated. The two files the
template renames at generation are read by the name they have here.
"""

import json
import re
import os
import sys

ROOT = "."

# The folders whose every file acts beyond its own path, and the single files that do.
ROOTS = ("deploy", "scripts", "tests/servers", ".github/workflows", "src/package-versions", "tools", ".claude", ".opencode")
SINGLE = (
    "Directory.Build.props",
    "src/Directory.Packages.props",
    ".dockerignore",
    ".gitattributes",
    "Dockerfile",
    "version.json",
    "CLAUDE.md",
    "AGENTS.md",
    "opencode.json",
)

# The names the template gives these files at generation: the registry names the file a solution has.
RENAMED = {".editorconfig.template": ".editorconfig", ".gitignore.template": ".gitignore"}


def shipped(template):
    """The files of the template whose merge reaches beyond their own path, as a solution has them."""
    for name in SINGLE:
        if os.path.isfile(os.path.join(template, name)):
            yield name
    for name, generated in RENAMED.items():
        if os.path.isfile(os.path.join(template, name)):
            yield generated
    for root in ROOTS:
        for folder, _, files in os.walk(os.path.join(template, root)):
            for file in files:
                path = os.path.relpath(os.path.join(folder, file), template).replace(os.sep, "/")
                yield path
    # A solution file states the build graph and a project states its references; both reach beyond their own
    # path in a merge, so a mask covers them, and the walk names them.
    for folder in ("gateway", "src/common", "src/services"):
        for child, _, files in os.walk(os.path.join(template, folder)):
            for file in files:
                if file.endswith((".sln", ".csproj")):
                    yield os.path.relpath(os.path.join(child, file), template).replace(os.sep, "/")


def matches(path, patterns):
    """git's own semantics: `*` stops at a slash, `**` crosses it, and a trailing folder covers its subtree."""
    return any(_matches(path, pattern) or path.startswith(pattern.rstrip("/") + "/") for pattern in patterns)


def _matches(path, pattern):
    """A pattern as git reads it: `*` and `?` stay inside one path part, `**` spans any number of them."""
    return re.fullmatch(_as_regex(pattern), path) is not None


def _as_regex(pattern):
    out = ""
    i = 0
    while i < len(pattern):
        if pattern.startswith("**/", i):
            out += "(?:.*/)?"
            i += 3
        elif pattern.startswith("**", i):
            out += ".*"
            i += 2
        elif pattern[i] == "*":
            out += "[^/]*"
            i += 1
        elif pattern[i] == "?":
            out += "[^/]"
            i += 1
        else:
            out += re.escape(pattern[i])
            i += 1
    return out


def main(template):
    registry = os.path.join(template, ".dotskit/protected-files.json")
    try:
        with open(registry, encoding="utf-8-sig") as file:
            entries = json.load(file).get("files", [])
    except FileNotFoundError:
        print(f"{registry} is missing: every file with a wide blast radius is registered (ADR-010)")
        return 1
    except ValueError as error:
        print(f"{registry} cannot be read as JSON: {error}")
        return 1

    patterns = [entry["pattern"] for entry in entries if entry.get("pattern")]
    files = sorted(set(shipped(template)))
    findings = [
        f"{path}: a file of the template with a wide blast radius, and no entry of .dotskit/protected-files.json names it"
        for path in files
        if not matches(path, patterns)
    ]
    findings += [
        f"{pattern}: an entry of .dotskit/protected-files.json names no file the template ships"
        for pattern in patterns
        if not any(matches(path, [pattern]) for path in files)
    ]

    for finding in findings:
        print(finding)
    return 1 if findings else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1]))
