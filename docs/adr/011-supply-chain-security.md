# ADR-011: Supply chain - publishing, quarantine, and what the tool trusts

**Status:** Accepted, 2026-12-16 (proposed 2026-11-28). Checkpoints 1–5 are in place; checkpoint 6 stays not applicable until the tool adds a plugin mechanism.

**Author:** Vladimir Savkin, the creator of DotNetSolutionKit

## Checkpoints

What of this decision is in place, and where each part lives. A reader deciding what the tool trusts finds the
state here instead of reading the whole document for a promise.

| # | Checkpoint | State | Where |
|---|---|---|---|
| 1 | Publishing is CI-only and secretless | **in place** | `release.yml`: OIDC through Trusted Publishing, no stored key |
| 2 | Both channels ship the same bytes, and the release carries their SHA-256 | **in place** | `release.yml` uploads `<package>.sha256` beside each `.nupkg`; `Generation/PackageTrust.cs` hashes the downloaded package and compares it with that hash, and with `Generation/LegacyPackageHashes.cs` for releases before 3.0 |
| 3 | A release is not taken young | **in place** | `Generation/ReleaseAge.cs` and `Generation/Cooldown.cs`: 48 hours by default, `cooldownHours` in the manifest raises it and never lowers it, `--cooldown 0` skips on purpose, a `DOTSKIT_TEMPLATE_PACKAGES` folder is exempt |
| 4 | A release flagged as compromised is refused | **in place** | `Generation/ReleaseAge.cs`: a `deprecation` on nuget.org or a published GitHub Security Advisory refuses the install whatever the flags say; lookup errors fail closed |
| 5 | Execution gates on the files that can run code | **in place** | the registry's `allowForce: false` and `gate: true` for the build imports, workflows, scripts and deploy files (ADR-010) |
| 6 | Isolation for a plugin mechanism the tool does not have | not applicable | the tool has no plugin mechanism |

## Context

`dotskit upgrade` writes source code, build definitions and CI workflows straight into a solution that runs in
production. A compromised distribution channel turns it into a delivery mechanism: a backdoor arrives inside
infrastructure plumbing that a person rarely reads line by line, and it arrives in every solution that upgrades
in the days after the malicious release.

The protection has to sit at the distribution boundary. It cannot cost a person a manual audit of every `.cs`
file per upgrade, and it cannot depend on a key that one compromised account lifts.

Before this decision, the tool's trust model was:

- **Publishing.** `release.yml` published with an OIDC token that nuget.org traded for a short-lived key
  (`id-token: write`, Trusted Publishing); no long-lived API key existed. The package went to nuget.org and to
  GitHub Packages from the same run.
- **Resolution.** The template package came from nuget.org by version. A release older than the first one
  published there came from the tag's archive on GitHub. `DOTSKIT_TEMPLATE_PACKAGES` named an opt-in local
  folder for runs that must not reach the network. Nothing checked the age of a release, its checksum against a
  second channel, or its compromise status.
- **Extensions.** The tool had no plugin mechanism: `Planning` and `Merging` are internal classes compiled into
  the binary, so there was no third-party code to isolate.

## Decision

### 1. Publishing stays CI-only and secretless

Local packing and publishing are forbidden. A release is built and published by `release.yml` alone, with an
OIDC token and no stored key. This holds today and the ADR records it as a rule: a `dotnet nuget push` from a
workstation is a defect to fix, not a shortcut.

### 2. Both channels ship the same bytes, and the tool compares them

A release publishes the same `.nupkg` to nuget.org and to GitHub Releases, and the GitHub Release carries the
SHA-256 of the file. Before `dotskit` installs a package it unpacks for an upgrade, it compares the hash of the
downloaded package with the hash in the GitHub Release of that version. A mismatch stops the run, naming both
hashes: one channel was modified, and which one cannot be told from the two alone.

This catches a compromise of either channel on its own: a poisoned package on nuget.org no longer matches the
attestation on GitHub, and a poisoned GitHub Release no longer matches what nuget.org serves.

The release side is in place since 3.0: `release.yml` writes `<package>.sha256` beside each `.nupkg` and uploads
both. A run again never rebuilds a package the release already carries - a rebuild is not the bytes nuget.org
took, and a fresh hash over them would accuse a clean release. On the tool side, `Generation/PackageTrust.cs`
verifies every downloaded and local package against the release hash (or `Generation/LegacyPackageHashes.cs`
for releases before 3.0).

### 3. A release is not taken young

`dotskit` reads the publication date of the version it is about to install and refuses a release younger than a
cooldown: 48 hours by default. The finding that a release is malicious usually comes after it is published, and
the window is the time the project and the community have to notice.

The cooldown is raised, never lowered, in `.dotskit/manifest.json`:

```json
{
  "_comment_cooldownHours": "The minimum age of a release before this solution takes it; at least the tool's own 48",
  "cooldownHours": 168
}
```

`--cooldown 0` skips the wait and prints what it skips: an upgrade to a release nobody has looked at yet.
Without an interactive terminal it needs `--cooldown 0 --yes`. A local feed named by
`DOTSKIT_TEMPLATE_PACKAGES` is exempt: a package built on the machine is not a published release.

### 4. A release flagged as compromised is refused, whatever the flags say

`dotskit` reads the package's deprecation status on nuget.org (`catalogEntry.deprecation`) and published GitHub
Security Advisories for the repository (`Generation/ReleaseAge.cs`). A version flagged as compromised does not
install as a target, including with `--cooldown 0`, and network, HTTP, or JSON lookup errors fail closed rather
than skipping quarantine. Reproducing a solution's existing base version for `dotskit init` or a three-way merge
base still verifies its SHA-256 hash (`Generation/PackageTrust.cs`), while skipping quarantine checks (cooldown,
deprecation, and advisory blocks) so a solution on a flagged version can upgrade off it. A compromised version is not rehabilitated; recovery
is a clean patch release with a new hash.

There is no override key. A flag that lifts a compromise block would be a single account whose loss disables the
protection for every solution, and the honest answer to "my release was flagged wrongly" is the next patch.

### 5. Execution gates on the files that can run code

Scanning every `.cs` on an upgrade costs a person time and produces noise on legitimate infrastructure code.
The files that can execute cannot be talked around: a `.csproj`, `.props` or `.targets` with an `<Exec>`, a
workflow, a shell script, a rule of the tool's own. ADR-010 gives these files `allowForce: false` and
`gate: true`: `--force` does not take them whole, and the stage that touched one ends with a check.

That is where the security posture lands in code: the target is the files whose content is a command, not every
source file of a solution.

### 6. Isolation for a plugin mechanism the tool does not have yet

Should `dotskit` ever take third-party extensions, they will run with fewer privileges than the CLI: no disk, no
network, no process, no environment - pure functions over an in-memory view of the repository, with writes and
commands left to the trusted core. The tool has no such mechanism today, and this ADR does not add one; it states
the boundary for the day it exists.

## Consequences

- A routine upgrade against a release past its cooldown runs with no prompt and no extra scan. The cost of the
  protection is paid once per release, by the project, not by each solution.
- A compromise of nuget.org alone, or of GitHub alone, is caught by the hash comparison. A compromise of both at
  once is not - no check can see that, and the cooldown is what covers the window in which it would be noticed.
- An enterprise that wants a month of quarantine sets `cooldownHours: 720` and never sees a young release;
  nothing in the tool lowers it.
- A release pulled on purpose - a fix wanted the same day - costs one flag and one confirmation, and the
  confirmation names what is skipped rather than asking "are you sure".
- The requirement is on the release pipeline: `release.yml` must publish the same file to both channels and put
  its hash in the GitHub Release, or the comparison has nothing to compare. A release that breaks that is a
  release the tool refuses.

## Alternatives

**Scanning every `.cs` on an upgrade.** Rejected: the maintenance cost sits on the tool, the false positives on
legitimate infrastructure code, and an obfuscated or generated payload passes a syntactic scan. The files that
execute are a smaller and more honest target.

**Automated bans from AI auditors, or an open vote.** Rejected for the same reason a flag on a release is not
automated: those signals are cheap to poison, a hallucinated finding bans a clean release, and a spam campaign
bans a competitor's. An auditor that flags files and lines for a person to read is useful; one that bans is not.

**A maintainer's key that lifts a compromise block.** Rejected: it is the single account whose compromise turns
off the protection for every solution, and it makes the block advisory.

**Trusting only the local feed.** Rejected: it pushes the whole verification onto each team, and a team that
copies packages between machines loses the provenance the pipeline already has.
