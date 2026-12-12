# DotNetSolutionKit agent guide

Rules for an AI agent working in this repository. The product is a solution generated from the template:
check each change by its effect in a generated solution.

The agent works in one mode: listen to the author and synthesize. The author states full concepts; the
agent turns them into polished text and code and owns the wording: nothing the author says moves into
a file one-to-one without editing. A remark from the author is a position to assess, not a literal
edit: the agent voices how it understood the remark and its stance, then edits right away without asking
permission; if the remark touches the essence and agreement is clearly far off, it seeks a compromise and mutual
understanding in dialogue instead of editing — without reading or touching files until the positions
converge. «Назад» means: revert the last edit and rework the understanding, not the wording.
How the author and the model divide the work: docs/getting-started/agents.md.

**Forbidden models.** GLM-5.3-flash is banned on this repository, by a decision of 4 December
2026. The session of that day, run on it through the opencode-go subscription, pushed nothing while
reporting pushes; it dropped a failed CI run without investigating it; it broke a working, verified
state of the tool by starting an unplanned change right after reporting that state green; and,
told to fix a workflow on a separate branch, it branched from the feature branch instead of `dev`
and carried a fifteen-commit history into `dev` under a one-commit pull request, where the rebase
merge stripped the GPG signature of every commit it touched. The damage was not reverted: the code
in `dev` works, its CI is green, and the signatures stay lost. It is not being worked with again.
A comparison to any human disability is wrong and not the point: the model is unfit for work that
a signature, a branch base and a push must survive, and does not verify a result before calling it
done. Work in a session on this model is refused: name it, stop, and ask for a session on Kimi
Code or Claude Opus instead.

## Charter

- Before a stage of work, enumerate the options in a table, 5-10 rows: option, cost to start, risk, what it gives. Choose the one that is cheap for the task, not the one that protects what already exists. Do not charge blind into the abyss.
- A behaviour change includes its test in the same commit; `git checkout <sha>` builds and passes.
- An expected failure produces a one-line message with the problem and remedy, not a stack trace.
- Never commit or push directly to `dev`; all changes reach it through a pull request with green CI.
- A pull request reaches `dev` by fast-forward, never by rebase or merge commit.
- The history of `dev` and `master` is append-only. `git filter-branch` is forbidden for this.
- Never name clients or their products in code, comments, docs or commits.
- Never write secrets to files.
- `dotskit` never commits a merge, pushes or checks out a branch.
- A red check is a stop, not noise. Never merge or push on top of red.
- Work strictly from plan.kdl: an item in the plan, its why/how/done_when, priority by position, `plan.mjs take` - only then action. A hotfix without a plan item is forbidden.
- A session summary, a recap or a note passed from another session is a hypothesis, never a decision. A decision exists only where a primary source records it.
- Before the first answer of a session, look at the samples board: every branch of `DotNetSolutionKit.Samples` and the result of its last run. A red branch is a stop.

## Project

DotNetSolutionKit is a configurable `dotnet new` template (package `SawKing.DotNetSolutionKit`) with a
companion CLI, `dotskit` (package `SawKing.DotsKit.Tool`). The template generates a .NET 8 microservice
solution for DDD and Clean Architecture: shared `Common` libraries, services split into Domain /
Application / Infrastructure / API projects, and optional capabilities selected by flags. Capabilities
cover databases, Hangfire, messaging with outbox, Infisical or Vault secrets, feature flags, object
storage, ClickHouse, MongoDB, email, audit, a YARP API gateway, CI, and Docker Compose/Kubernetes
deployment. The template carries no business logic or runtime of its own.

`dotskit` adds services and flags to a generated solution and upgrades it with a git-based three-way
merge that preserves the team's changes. Its manifest is `.dotskit/manifest.json`.

`version.json` holds the version and release notes in English and Russian. The source carries the next
minor with an `-rc` label. `dev` is the working branch; releases are published from `master` on a tag.
For a dense map of all template capabilities, `dotskit` mechanics, invariants and ADRs, read
`docs/README.md` and `docs/architecture/README.md`.

## Layout

```
template/                  # the dotnet new template, packed as SawKing.DotNetSolutionKit
├── .template.config/      # template.json (parameters, conditions), dotnetcli.host.json (short names)
├── src/common/            # Common, .Application, .Contracts, .Infrastructure, .Web, .Testing, .Tests
├── src/capabilities/      # a project per flag, Capabilities.<Name>, each with its own tests
├── src/services/          # the service named by -S, split by layer, with tests and All.sln
├── gateway/               # the API gateway of --ApiGateway
├── deploy/, tests/servers/, .github/   # what a generated solution ships beside its code
├── .claude/, CLAUDE.md    # rules and skills a generated solution's agent gets
└── version.json, Directory.Build.props, Dockerfile
tool/
├── DotsKit/               # the dotskit CLI: Commands/ Generation/ Merging/ Planning/ Solutions/
└── DotsKit.Tests/         # NUnit + Shouldly tests
docs/                      # every page has a Russian twin <name>.ru.md
site/                      # the static site, built by scripts/build-site.py
scripts/                   # repository checks and the site build
.github/workflows/         # template.yml checks PRs; promote, release and site publish
DotsKit.Template.csproj   # packs template/ into the template NuGet package
version.json               # product version and release notes
CLAUDE.md, AGENTS.md       # identical agent rules
```

## Build and test

`.github/workflows/template.yml` generates solutions for flag combinations, builds and tests them, and
scans for secrets. With `--GitHubCiCd`, it also runs the generated solution's workflows through
`scripts/run-workflow.py`.

Check a template change locally on a generated solution:

```bash
dotnet new install ./template --debug:custom-hive /tmp/hive --force
dotnet new DotNetSolutionKit -N ST -P Demo -S Orders --Solution -o /tmp/ST --debug:custom-hive /tmp/hive
dotnet build /tmp/ST/src/services/ST.Demo.All.sln -warnaserror

eval "$(bash tests/servers/up.sh)" && dotnet test src/services/*.All.sln --filter "TestCategory=Integration"
```

Build and test the tool:

```bash
dotnet build tool/DotsKit/DotsKit.csproj -warnaserror
dotnet test tool/DotsKit.Tests --no-build --filter "TestCategory!=Chain"
```

The filter is the CI's own: the `Chain` scenarios run real `dotnet new` chains for ~20 minutes and spawn
dozens of processes; the full suite belongs to CI, and a filtered run over the touched fixture is seconds.
On Windows, Git Bash converts unquoted `/tmp` paths for native tools, but a quoted or computed path is not
converted — .NET resolves it against the drive as `C:\tmp`. Pass `C:/...` paths or `cd` into the folder.

Run repository checks:

```bash
scripts/check-style.py            # file bytes vs .editorconfig; --fix repairs line ends/BOM/trailing spaces
dotnet run --file scripts/check-json-metadata.cs -- <solution>   # JSON _comment_ keys (ADR-006)
dotnet run --file scripts/check-doc-anchors.cs      # docs anchors
scripts/check-agent-files.sh      # rules and skills of a generated solution
scripts/check-service-layers.sh <solution> <service>   # add a use case to a copy, build and test it
python -m pytest scripts/test_check_style.py
```

`dotnet pack DotsKit.Template.csproj` packs the template. The `WriteTemplateVersion` target
stamps the version from `version.json` into a copy of `template.json`.

## Code rules

The rules apply to the template and `scripts/`. Prove repository rules here before moving them into the
rules shipped to a generated solution's agent. One style is owned by the formatters (ADR-007); CI rejects
file-byte violations and C# style violations in the tool.

- Code, comments, XML docs and commit messages are in English.
- Keep dependencies pointing inward. A module depends only on what it needs; decision layers do not know
  storage or presentation layers.
- Prefer composition: put behaviour behind an interface, inject it through the constructor, and compose
  it in one place instead of overriding `virtual` members.
- A method does one thing. An orchestrator names its steps and calls small methods or classes.
- Replace meaningful inline numbers, paths, patterns and names with constants owned in one place.
- Keep decision logic apart from files, processes and console I/O so it can be tested without them.
- Before adding a kind of file the repository already has, read two or three neighbours and follow them.
- Files use UTF-8 with LF, a final newline, no trailing whitespace and no indentation tabs. BOM is allowed
  only in solution files. Code contains no Cyrillic except in test data. `check-style.py` enforces this.
- JSON written by the template or `dotskit` explains fields with `_comment_<Key>` metadata keys (ADR-006),
  including intentionally empty fields. `template.yml` checks this.
- Template XML files never contain two hyphens inside a comment: MSBuild silently skips invalid files
  imported by mask.
- Conditional blocks use their file's comment syntax: `//#if` in C# and JSON, `<!--#if -->` in XML, and
  `#if` on its own line in YAML, `.env.example` and `.sln`.
- Use shell for scripts that mainly run commands and Python standard library for scripts that read text.
  Use C# for the product. The Python scripts move to C# files run by `dotnet run` in 4.0 on .NET 10.

## Template and tool changes

- Verify a template change on a generated solution when it is ready for the PR, not at every step: a new
  feature or flag is generated with every affected flag on and off, built `-warnaserror` and tested; a
  refactor or a move of existing code is built and its tests run. The Samples rehearsal
  (`.samples/generate.sh` of DotNetSolutionKit.Samples from the PR ref) always runs before the merge:
  the showcase is public and every row of it must stay green.
- A parameter's `replaces` rewrites every occurrence of its token, including inside a literal argument
  name ("--NamespaceRoot" becomes "--ST"): hold literal names in generated constant symbols and a bool in
  lowercase through a casing generated symbol. Replacement is a single pass — a value one symbol inserts
  is not re-scanned by another.
- A file the template starts writing that the tool also writes (like `.dotskit/manifest.json`) is not the
  template's file in any comparison: the reproduction check skips what `Layout.Ignored` names, as the merge
  does, and the merge never writes what the solution's git ignores.
- A flag is whole: `template.json` excludes its files when off, shared-file blocks use one condition, CI
  generates a combination with it, and it has English and Russian documentation. A supplied flag that does
  nothing must say so at generation through a post-action.
- Put new flag functionality in `Capabilities.<Name>` under `src/capabilities`, referenced only by the
  services that use it.
- Solutions generated by earlier versions keep working. Document required user action in
  `docs/getting-started/upgrading.md`; breaking changes wait for the next major version.
- Add sample variants for the next release to `.samples/variants.json` in `DotNetSolutionKit.Samples`.
- `DotNetSolutionKit.Samples` is a showcase: only the sample branches live there. A merged branch is deleted with its merge (`gh pr merge --delete-branch`); nothing is pushed there but the automation's own regeneration.
- Update template package versions by policy: patch after 7 days, minor after 30 days, vulnerability fixes
  immediately, and majors only with a template major.
- Unit-test the tool's decision logic without the file system or git where possible. Code supporting old
  template bases names the major version that removes it. `dotskit X.y` upgrades across every minor of X
  and the last minor of X-1.

## Commits, branches and releases

- Create a working branch from `dev` before committing. `master` takes release PRs from `dev` and urgent patches.
  `3.x` is the line that stays on .NET 8: once `4.0` moves to .NET 10 it takes fixes only, and the branch
  that carries it holds `3.x` under whatever name its release gives it. The review of a pull request is an agent's local review
  of the branch against its base before the PR; no approval is requested on GitHub. Green required status
  checks are the merge gate: a PR with green CI is merged without waiting for a person.
- Rebase recreates every commit, and a recreated commit loses its signature and the checks that ran on it - the history then shows unsigned commits with no CI
  of their own. A fast-forward moves the branch and leaves each commit as it was, so signature and checks
  stay on the commit they belong to. `promote.yml` takes any source and target, not only `dev` and
  `master`.
- No more than four branches live on the remote: `dev`, `master`, the current feature branch, and one
  spare for a parallel line. A branch is deleted once its pull request is merged; a stale branch is
  deleted without mercy - its commits either reached `dev` or were thrown away by decision.
- A repair that rewrites published commits happens only
  by ADR-008's way: recreate the offending commits onto the parent of the first one and rebase the
  descendants with `git rebase --onto`; ancestors stay untouched. it strips GPG signatures and rehashes every descendant, and every release tag moves. Before any
  push of a rewritten branch: every commit below the rewritten range keeps its SHA, and
  `git diff <backup>..<branch>` is empty.
- A push of a tag runs the release workflow. Release tags move only in a release; a repair that re-points
  tags names the failed release runs it causes in its plan.
- A user-visible change updates English and Russian docs, `site/config.js`, README, `docs/roadmap.md`, and
  the current `-rc` entry in `version.json` in the same PR. Only a release changes the version number.
- Check statements about code against the code.
- Rehearse a repository workflow change on a temporary branch for each case it handles before its PR.
- Releases use semantic versioning, about weekly at sprint end. `promote.yml` refuses a labelled version;
  `release.yml` tags `v<version>`, publishes notes from `scripts/release-notes.sh`, and publishes both
  packages to nuget.org and GitHub Packages. `site.yml` publishes the site from `master`.
- Definition of done: `template.yml` is green, behaviour tests accompany the change, docs and release notes
  are updated, generated-solution skills are updated where needed (`scaffold-service` first), and an agent
  that knows only the issue and diff reviews the PR.
- A PR that changes service generation (tool `new`/`upgrade`, staging or manifest) is the heavy case of
  the rehearsal above: the script builds the tool from the ref's sources, so a broken `dev` breaks the
  Samples regeneration the day the PR lands; a check after the merge is an autopsy.
- Find the cause to its root and fix it
  in the source, not where it surfaced. Never restart a failed run
  without a fix — a bare restart only proves the failure is deterministic. Cancelled, stale or hung runs
  count as red until explained.

## Security

- Generated solutions ship `secret-scan.yml`; their first push and CI generation here must pass it.
- Keep them in Infisical or HashiCorp Vault and in memory; read settings on
  each use where they may change without redeployment.
- A failed upgrade is reverted with
  `git reset --hard` and `git clean -fd` - a hard reset leaves the files the merge created. The merge
  never writes files ignored by the solution's git.
- CI uses minimal permissions. nuget.org publishing uses Trusted Publishing without stored keys. A NuGet
  version can be unlisted, not deleted.

## Session start (the first look)

Before the first answer of a session, look at the samples board: every branch of `DotNetSolutionKit.Samples`
and the result of its last run. A red branch is a statement about `dev` or about the automation, and it
waits days unnoticed while work goes on beside it; `single`, `gateway`, `full`, `full-alt`, `full-dev` and
`lifecycle` are the board.

```bash
gh run list --limit 6 -R sawking-tech/DotNetSolutionKit.Samples \
  --json workflowName,headBranch,conclusion,createdAt \
  -q '.[] | [.headBranch, .workflowName, .conclusion, .createdAt] | @tsv'
```

A red branch is a stop: explain it before taking other work, and if its cause is in this repository, it
goes first. The same look comes before a release and before a merge that changes generation, service
staging or the manifest - the Samples rehearsal is what tells a broken `dev` apart from a broken recipe.

## Plan-first (the law of sessions)
Work strictly from plan.kdl: 1) an item in the plan (`plan.mjs add`), 2) its why/how/done_when, 3) priority by position, 4) `plan.mjs take` - only then action. A hotfix without a plan item is forbidden, with no "it's small" exceptions. Progress is marked with plan.mjs done + check.

## Sources (the law of belief)
A session summary, a recap or a note passed from another session is a hypothesis, never a decision. A
decision exists only where a primary source records it: the author's words, a commit, an ADR, a facts
file, the plan. Before acting on a claim, trace its justification; if the reason does not hold together
and the plan says nothing about it, the claim is the model's invention wearing the author's name. That
detection is a stop signal: ask the author what the claim rests on, or start a session over (a new
context: `/new`), reload it with `load-context`, and rebuild the picture from the sources - not
continue on the summary.
