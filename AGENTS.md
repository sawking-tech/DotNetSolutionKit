# DotNetSolutionKit agent guide

Rules for an AI agent working in this repository. Verify every change by its effect in a generated solution.

## Mode & forbidden models

- Author states concepts and positions; agent synthesizes code and docs. A remark is a position to assess: state your understanding and stance, then edit directly (if core disagreement exists, align in dialogue before touching files). «Назад» = revert last edit and rework understanding. See `docs/getting-started/agents.md`.
- **Forbidden model:** `GLM-5.3-flash` is banned (decision 2026-12-04: unverified claims, dropped failed CI, wrong branch base, unsigned rebase). Refuse sessions on it and ask for Gemini 4 Neon, Gemini 4 Hydrogen, Claude Opus, or Kimi Code.

## Charter

- Before a stage, list 5–10 options (`option | cost | risk | gives`) and pick the cheapest valid one.
- Behavior changes include tests in the same commit (`git checkout <sha>` builds and passes).
- Expected failures print a one-line problem + remedy, never a stack trace.
- Never commit/push directly to `dev`, `trunk`, or `master`; all changes enter `dev` via PR with green CI and fast-forward via `promote.yml` (never rebase/merge commit, preserving GPG signatures and checks; `dev`/`master` history is append-only, `git filter-branch` forbidden).
- A red check is a stop, never noise. Find and fix the root cause; never restart a failed run without a fix.
- Never name clients/products in code/docs/commits; never write secrets to files (`secret-scan.yml` must pass); `dotskit` never commits a merge, pushes, or checks out a branch.

## Project & layout

DotNetSolutionKit is a `dotnet new` template (`SawKing.DotsKit.Template`, .NET 10) and companion CLI `dotskit` (`SawKing.DotsKit.Tool`, `.dotskit/manifest.json`). `version.json` holds the manual version (`-rc` on `dev`/`trunk`) and EN/RU release notes.
- Maps & layout: `docs/README.md`, `docs/architecture/README.md`, `docs/getting-started/layout.md`.
- Repo roots: `template/` (`.template.config`, `src/common`, `src/framework`, `src/capabilities`, `src/services`, `gateway/`, `deploy/`, `tests/servers/`, `.github/`), `tool/` (`DotsKit`, `DotsKit.Tests`), `docs/` (`<name>.md` + `<name>.ru.md`), `site/`, `scripts/`, `.github/workflows/`.
- Agent harness links (fresh clone): `python scripts/sync-agents.py` links `.agents/skills/` to local harness dirs via NTFS junction / POSIX symlink.

## Session start, plan & sources

- **First look:** inspect `DotNetSolutionKit.Samples` (`single`, `gateway`, `full`, `full-alt`, `full-dev`, `lifecycle`) before the first answer; a red branch stops other work if its cause is here:
  ```bash
  gh run list --limit 6 -R sawking-tech/DotNetSolutionKit.Samples --json workflowName,headBranch,conclusion,createdAt -q '.[] | [.headBranch, .workflowName, .conclusion, .createdAt] | @tsv'
  ```
- **Plan-first:** work strictly from `plan.kdl` (`plan.mjs add` -> `why`/`how`/`done_when` -> `take` -> action -> `done` + `check`). No hotfixes without a plan item. Any user remark, pain point, or discovered anomaly is immediately added to `plan.kdl` with priority (`--before`/`--after`) without asking.
- **Sources:** session recaps/notes are hypotheses, never decisions. Verify claims against primary sources (author words, commits, ADRs, `plan.kdl`). Unjustified claims are a stop signal (`/new` + `load-context`).

## Build, test & checks

```bash
# Template (local check; on Windows pass C:/... paths, not /tmp)
dotnet new install ./template --debug:custom-hive C:/t/hive --force
dotnet new DotNetSolutionKit -N ST -P Demo -S Orders --Solution -o C:/t/ST --debug:custom-hive C:/t/hive
dotnet build C:/t/ST/src/services/ST.Demo.All.sln -warnaserror
eval "$(bash tests/servers/up.sh)" && dotnet test src/services/*.All.sln --filter "TestCategory=Integration"

# Tool
dotnet build tool/DotsKit/DotsKit.csproj -warnaserror
dotnet format tool/DotsKit/DotsKit.csproj --verify-no-changes
dotnet format tool/DotsKit.Tests/DotsKit.Tests.csproj --verify-no-changes
dotnet test tool/DotsKit.Tests --no-build --filter "TestCategory!=Chain"

# Repo checks
python scripts/check-style.py            # --fix repairs line ends/BOM/trailing spaces
dotnet run --file scripts/check-json-metadata.cs -- C:/t/ST
dotnet run --file scripts/check-doc-anchors.cs
scripts/check-agent-files.sh
scripts/check-service-layers.sh C:/t/ST Orders
python -m pytest scripts/test_check_style.py
```

## Code, template & tool rules

- Code, comments, XML docs, and commits are in English (no Cyrillic in code outside test data). UTF-8 LF, final newline, no trailing whitespace, no indentation tabs (BOM only in `.sln`).
- Inward dependencies (`DisableTransitiveProjectReferences=true`); prefer composition over `virtual` overrides; single-purpose methods; extract constants; isolate decision logic from I/O; read 2–3 neighbours before adding a file kind.
- `tool/DotsKit` follows the same architectural standards as the template (DI, explicit interfaces, encapsulation, no mutable singleton/static test state) and runs isolated parallel tests via `CliTestExecutionContext`.
- Every test must guard a real invariant or regression (no filler or duplicate tests); parameterize data-driven cases (`[TestCase]` / `[TestCaseSource]`); keep one focused responsibility/component per test file.
- JSON written by template/`dotskit` documents fields with `_comment_<Key>` / `_note_<Topic>` (ADR-006). Template XML never contains `--` inside comments. Conditional blocks: `//#if` (C#/JSON), `<!--#if -->` (XML), `#if` on own line (YAML/`.env.example`/`.sln`).
- Scripts: shell for command runners, Python stdlib for text processing (migrating to .NET 10 single-file C# in 4.0).
- Template `replaces` is single-pass and rewrites tokens even inside literal strings: keep literal flag names/lowercase bools in generated symbols.
- `Layout.Ignored` files (e.g. `.dotskit/manifest.json`) are skipped in reproduction/merge; upgrades never overwrite git-ignored files; failed upgrades revert via `git reset --hard && git clean -fd`.
- New flags: isolate into `src/capabilities/Capabilities.<Name>`, add `template.json` conditions, CI combinations, and EN/RU docs; emit a post-action notice if a supplied flag has no effect.
- Compatibility: keep earlier-version solutions working (`docs/getting-started/upgrading.md`); `dotskit X.y` upgrades across all minors of `X` and the last minor of `X-1`. Package bumps: patch 7d, minor 30d, CVE immediately, major with template major.
- `DotNetSolutionKit.Samples`: showcase only; delete merged branches (`gh pr merge --delete-branch`); `.samples/generate.sh` rehearsal runs before merging service-generation/manifest changes.

## Branches, PRs & releases

- Branch from `dev`; keep <=4 remote branches (`dev`, `master`, active feature, 1 spare) and delete merged/stale branches immediately.
- PR review is local (`git diff <base>...HEAD`) before opening; green required CI is the merge gate.
- `trunk` moves only from `dev` via `promote.yml` fast-forward; `3.x` carries .NET 8 fixes. Releases (`master` from `trunk` via `promote.yml`, no `-rc` label) trigger `release.yml` (tag `v<version>`, notes via `scripts/release-notes.sh`, OIDC Trusted Publishing to nuget.org & GitHub Packages) and `site.yml`.
- Published history rewrites follow ADR-008 (`git rebase --onto`, empty `git diff <backup>..<branch>`). Workflow changes are rehearsed on temporary branches per case before PR.
- DoD: `template.yml` green, behavior tests, EN/RU docs + `site/config.js` + `version.json` `-rc` entry + generated-solution skills (`scaffold-service` first) updated, local diff review passed.
- Site changes (`site/`, `index.html`, `docs.html`, `samples.html`, `scripts/build-site.py`) require a local layout smoke (`build-site.py` + local HTTP server + visual screenshot inspection in dark/light themes, EN/RU, and desktop/tablet/mobile widths) before PR.
