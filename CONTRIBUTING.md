# Contributing

## Branches

- `dev` is the buffer branch where pull requests land first; it takes no direct pushes.
- `trunk` is the verified sprint line, fast-forwarded from `dev` after `full-dev` sample CI passes.
- `master` is the last release. It takes only the release fast-forward from `trunk`, and a patch for the
  release when one cannot wait for the next.
- `3.x` is the .NET 8 maintenance line once 4.0 is out: its fixes go there through pull requests.

## Changes

A pull request into `dev` publishes nothing, so a small one is fine. Each pull request waits for a full run
of the checks, though, so it pays either to put related pieces of work into one pull request, or to keep
several pull requests going at once and work on one while the checks of another run.

- The pull request runs [template.yml](.github/workflows/template.yml): it generates a solution for each
  combination of flags, builds it, runs its tests and scans it for secrets. It has to be green before the
  merge.
- What the change generates has to be green too, and template.yml checks that as well. In the
  combinations with `--github-cicd` it runs the workflows the solution ships - `ci.yml` with its test
  servers, integration tests and coverage threshold, `secret-scan.yml`, `api-diff.yml` - with
  [scripts/run-workflow.py](scripts/run-workflow.py), on the runner and nothing published. That their
  `uses:` steps run on GitHub itself is what the `full-dev` branch of
  [DotNetSolutionKit.Samples](https://github.com/sawking-tech/DotNetSolutionKit.Samples) shows: it is
  regenerated from `dev` as soon as `dev` moves, and its CI runs then.
- A change in what a generated solution does comes with a test of that behaviour in the template's tests.
- A change to a workflow of this repository is run on a temporary branch first, for each case it
  handles - the one that succeeds and each one that refuses - before its pull request: a workflow that
  does not work never reaches `dev`, let alone `master`. A rehearsal publishes nothing.
- `dev` carries the next minor version with a pre-release label in [version.json](version.json), starting
  at `-alpha.1` (for example `4.1.0-alpha.1`) and progressing through `alpha.1` -> `alpha.2` -> `beta.1` ->
  `beta.2` -> `rc` stabilization before release, with one entry of release notes for it. A change a user of
  the template sees adds a line to that entry, in the same commit, and leaves the number alone; a change
  that breaks solutions of the current major version and comes without a short way to update them makes it
  the next major, `5.0.0-alpha.1`, with the update described in [upgrading](docs/getting-started/upgrading.md).
  The release notes name what the version is about, for whoever decides to update, in a sentence each; they
  are not a log of every change. The details are in the commits and the documentation, the steps to update
  in upgrading.
- Documentation and the site (`docs/`, `index.html`, `docs.html`, `site/`) change in the same pull request
  as what they describe. The site is published from `master` by [site.yml](.github/workflows/site.yml),
  which promote.yml starts once master has moved; it writes the notes of the released versions from
  `version.json` into `index.html`, so the site describes the released version. Site copy or preview notes
  can also be published manually from `trunk` without releasing `master` via
  `gh workflow run site.yml --ref trunk -f publish=true`.

## Definition of done

A task is done when its issue's own "Done when" holds and so does every line here that applies to it.

- `template.yml` is green on the pull request.
- A change in behaviour comes with its test, in the same commit: what a generated solution does - in the
  template's tests or `template.yml`.
- A change to the template is checked on a generated solution: the flags it touches generated on and off,
  the solution built with `-warnaserror`, its tests passed.
- A change a user of the template sees is in the docs, in English and in Russian (`<name>.ru.md`, listed in
  `site/config.js`), in the README and in `docs/roadmap.md`, and adds a line to the current pre-release
  entry of `version.json`. A breaking one waits for the next major version and is described in
  [upgrading](docs/getting-started/upgrading.md).
- A change in what a generated solution gets, or in how it is generated, is in the skills the solution
  ships, `scaffold-service` first.
- A change to a workflow ran on a temporary branch first, for each case it handles.
- What a text says about the code - a doc, a comment, a commit message - is checked against the code; no
  name of a client or of its product appears anywhere.
- Before the pull request, an agent that knows only the issue and the diff reviewed it, and each finding is
  fixed or answered.

## Releases

The template follows semantic versioning. Its version and release notes are in `version.json`, in the same
shape as a generated solution's ([ADR-004](docs/adr/004-product-version-by-hand.md)).

What `master` receives is published: the GitHub release, the package on nuget.org and in GitHub Packages.
A release comes about once a week, at the end of a sprint, when the work done is worth one, and only
then:

- inside the template: `template.yml` is green on the last commit of `dev`;
- outside it: `full-dev` in DotNetSolutionKit.Samples is regenerated from that commit, and its CI is green;
- the life of a solution: the branch `lifecycle` of the samples is built from that commit - a solution made
  with the template alone two minors back, then described, upgraded and grown by `dotskit` - and its CI is green;
- the batch is finished: nothing begun and left undone is in `dev`.

Before the release, one commit on `dev` takes the label off: `4.1.0-rc` becomes `4.1.0`, and so does its
entry of notes; [promote.yml](.github/workflows/promote.yml) refuses a version that still has a pre-release
label, and the site keeps JSON-LD on the latest released version. The minor version grows by exactly one
from release to release. The notes have a headline naming the change a user of the template gains most from,
and lines checked against the commits since the last release. After the release, `dev` takes the next minor
starting at `-alpha.1` (`4.2.0-alpha.1`) with an empty release-notes entry.

The release is then fast-forwarded from `trunk` into `master` (typically via `promote.yml`, or a pull
request from `trunk` into `master` labelled `release`).

Merged into `master`, it makes [release.yml](.github/workflows/release.yml) tag `v<version>`, wait for
`template.yml` on that commit and publish: the GitHub release with the version's notes
(`scripts/release-notes.sh <version>` prints the same text), the package
`DotsKit.Template.csproj` packs, on nuget.org as `SawKing.DotsKit.Template` (the `3.x` line also packs under
the legacy id `SawKing.DotNetSolutionKit` as the rename bridge), and the tool
`dotskit` of the same version, packed from `tool/DotsKit` as `SawKing.DotsKit.Tool`. `release.yml` pushes
to nuget.org first (the tool before the template), waits for nuget.org to index and add its repository
counter-signature (`.signature.p7s`), verifies every packed entry byte-for-byte, and uploads those exact
signed `.nupkg` files and their `.sha256` hashes to the GitHub release and GitHub Packages so every
channel serves identical bytes (ADR-011). nuget.org takes them by Trusted Publishing, with no stored key:
the policy of the profile `sawking.tech` names this repository and `release.yml` and covers `SawKing.*`. A
version on nuget.org cannot be deleted, only unlisted. Once `promote.yml` completes, `samples-dispatch.yml`
triggers `regenerate.yml` and `lifecycle.yml` in DotNetSolutionKit.Samples immediately.

A patch version is only for a fix that cannot wait for the next release. If `dev` can be released as it is -
what is new in it is finished or behind a flag - the fix goes into `dev` and `dev` is released. If it
cannot, the fix is a pull request into `master` that raises the patch version, as `2.7.1`, with its own
notes; once released, `master` is merged into `dev`. A gap in patch versions is allowed.

`dotskit` takes a solution of any earlier release and leads it to the tool's version a part at a time
(`TemplateVersions` in `tool/DotsKit`); the run the tests prove end to end is from the last minor of the
previous major, and the code kept for an older base names in a comment the major version that removes it.
The template's own packages move by this policy: a patch after
7 days, a minor version after 30 days, a fix of a vulnerability at once, a major version only with a major
version of the template, and never a version under a licence the template cannot ship.

A fix of the .NET 8 line is a pull request into `3.x`; `3.x` releases `3.*` versions only, and their GitHub
release is not marked latest. Every release on a maintenance line (`3.x`) must preserve a conflict-free
`dotskit upgrade --all-at-once` path onto the current major line (`master`, `4.x`): any `template/` change
shipped on `3.x` must already exist on `4.x` and be verified end to end on a real stand before tagging.
