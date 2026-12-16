# dotskit (`SawKing.DotsKit.Tool`)

**A lifecycle CLI for .NET solutions built on `DotNetSolutionKit` ([SawKing.DotsKit.Template](https://www.nuget.org/packages/SawKing.DotsKit.Template)) - from initial scaffold to continuous evolution.**

`dotskit` scaffolds a solution with the template, adds new services and infrastructure capabilities
(`Capabilities.*`) to existing ones, and upgrades your repository to newer template versions. Where both
the team and the template changed the same file, it merges the two the way git merges branches, keeping
your team's code.

**v3.x is the final major line for .NET 8.** It receives bug fixes, with no guarantee of new capabilities;
the next major release (**v4.0**) moves to **.NET 10**, and `dotskit upgrade` is the path to it.

**Documentation, in English and Russian: [docs](https://github.com/sawking-tech/DotNetSolutionKit/blob/master/docs/getting-started/tool.md)**

## Install

```bash
dotnet tool install -g SawKing.DotsKit.Tool
```

`dotskit X.Y.Z` generates with `SawKing.DotsKit.Template` `X.Y.Z`, which it installs from NuGet into a hive
of its own, without touching the templates `dotnet new install` keeps.

## Commands

```bash
# in an empty folder: a solution with its first service
dotskit new -N Shop -P Market -S Orders

# in the solution: one more service, with the solution's names, database and deployment
dotskit new -S Billing --storage true

# in the solution: a capability for a service it has
dotskit new -S Orders --mongodb true

# any solution since 2.0.0 (a v1 solution: by hand to 2.0.0 first, then init)
dotskit upgrade

# an upgrade stopped at conflicts: resume it
dotskit upgrade --continue
```

## How it works

- **Preview before write.** Every command prints the file plan and why, and asks before writing; `--yes`
  writes without asking.
- **A 3-way git merge, part a run.** `dotskit upgrade` merges the shared files first, then one service at a
  time, and a run stopped by a conflict resumes where it stood (`--continue`); `--all-at-once` takes every
  part in one merge. A run that fails puts the tree back; git history keeps what the team wrote.
- **References repaired.** A template update that moves types across projects - the split of `Common` into
  `Capabilities.*` in 3.0 is one - leaves the build broken until each moved type is wired to its new home.
  `dotskit` wires the project references, namespaces and `using` lines itself, and formats the template's
  code by the team's `.editorconfig` before the merge.
- **The team keeps the last word.** `.dotskit/manifest.json` records the solution's configuration (commit it
  with the code), and `.dotskitignore` names the files an upgrade leaves alone, with `@2.9`, `@2` or
  `@major` pins.
- **SDK preflight and diagnostics.** Before writing, `dotskit` checks installed `.NET` SDKs against the
  target `global.json` and stops with an OS-specific install command if the required SDK is missing
  (`--no-build` skips the check). Inside a solution, structured JSONL logs are written to `.dotskit/logs/`
  (auto-excluded in `.git/info/exclude`, rotated automatically) capturing terminal output, phase timings,
  and exceptions without cluttering stdout/stderr; pass `--verbose` or `DOTSKIT_LOG=debug` to include
  external `git`/`dotnet` calls for bug reports. Transient network errors when fetching template packages
  or GitHub tags are retried automatically.

Every git command the tool runs, and what each does to the repository:
[tool.md, The git commands dotskit runs](https://github.com/sawking-tech/DotNetSolutionKit/blob/master/docs/getting-started/tool.md#the-git-commands-dotskit-runs).
It never commits the merge, never pushes and never checks out a branch. What a release asks by hand:
[upgrading.md](https://github.com/sawking-tech/DotNetSolutionKit/blob/master/docs/getting-started/upgrading.md).

The template works without the tool, with no runtime lock-in; `dotskit` is the way a solution stays with it.

## Star the repositories - stars directly support the project and help other .NET teams discover it

- **[DotNetSolutionKit](https://github.com/sawking-tech/DotNetSolutionKit)** - the template and the `dotskit` CLI
- **[DotNetSolutionKit.Samples](https://github.com/sawking-tech/DotNetSolutionKit.Samples)** - live solutions rebuilt from every release, their CI checked on every change

MIT License. By Vladimir Savkin ([sawking.tech](https://sawking.tech)).
