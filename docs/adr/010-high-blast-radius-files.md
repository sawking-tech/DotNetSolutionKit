# ADR-010: Files with a wide blast radius - a registry of facts, and the graph they derive

**Status:** Partially accepted, 2026-11-28; 3.0 implements the first step, the reference implementation is the goal

**Author:** Vladimir Savkin, the creator of DotNetSolutionKit

## Context

The template ships files that act on more than the project they sit in: `Directory.Build.props` sets a property for
every project below the root, `src/Directory.Packages.props` names every package version, a root `.editorconfig`
states the style of every file, `*.sln` holds the build graph. A merge that takes one of them badly breaks code the
template never wrote, and the errors appear far from the file that caused them.

The tool knows some of this and knows it as folder names in `UpgradeParts` and as fixed rules in `ReferenceRepair`.
Nothing states what a file is, what its merge reaches, or what may be done when it breaks. Nothing states why the
nodes of the plan are the ones they are either: the list follows the shape of the code, and the reason for it exists
only in the memory of whoever wrote it.

## Decision

Two things are separated: **what a file is**, and **what the tool does about it**.

The goal: the plan is a function of the two template outputs and the registry - the same three inputs give the same
plan - and every stage can be justified from them: this file declares this property, that property puts the file in
this stage, the graph puts the stage here. 3.0 takes the first step; the rest follows.

### A team can prepare before the merge

The template publishes what it imposes; a team answers what it accepts in its own file. The
template's entries are read before anything is merged, so a team whose hub, legacy project or global file a new
template entry reaches sees that before the run rather than after it. It can answer in its own file - tighten
`allowForce`, make the file `absorbed` so it stays inside its parent's stage instead of becoming one of its own - or
prepare a wrapper: a `composable` rule moved into an imported file under a condition, so it acts on the template's
projects and no others.

### A format the template missed

A file the template ships and does not register stops the run: a path that falls into no stage is a defect of the
derivation, named with its path before the first merge.

Registering it gives the path a stage, so the upgrade arrives in steps a person follows, each checked and each
revertible, instead of one merge whose failures land together. Behaviour is the part registration does not give: the
strategy for a class sits in the binary, so a registered file may still have no compensation.

A plugin architecture closes that too. A rule travels with a resolver and a compensation for its format, so a team
answers an unclassified file in its own registry rather than waiting for a release, and the template may take that
rule over later. Until it does, the gap costs a team a controlled upgrade rather than a blocked one.

The registry today travels inside the template. Read from the repository instead, a rule and a newly classified file
would reach the plan before the release that carries them, and a fix to a staging rule would need no release at all.

### Why the nodes exist must be answerable

Today the answer to "why these nodes" is "because `UpgradeParts` names these folders", which states the shape of a
function and gives no reason. A solution whose projects are arranged differently gets nodes that make no sense for
it, and nobody can say which part is wrong.

The reference implementation answers it from the facts: a file states what a break in it reaches, whether it owns a
stage of its own or belongs inside another's, how a conflict on it is settled, whether the stage that touched it ends
with a check, and whether `--force` may take it whole. Those facts and the tree are the whole input, so every stage
can be traced to the entries that produced it.

### The reference implementation states those facts as atoms

The six classes are a shorthand. Under them are five independent properties, and a class is a preset of them. This
is the shape the decision settles on; 3.0 states the class and keeps the strategy in code.

| Atom | Values, strictest first | What it says |
|---|---|---|
| `impact` | `both`, `horizontal`, `vertical`, `none` | what a break in the file reaches: the whole repository, its neighbours, what sits below it, nothing |
| `stage` | `self`, `anchor`, `absorbed` | a stage of its own, an owner of a batch, or a file inside a parent's batch |
| `merge` | `manual-only`, `preserve-user`, `structural`, `auto` | how a conflict on it is settled |
| `gate` | `true`, `false` | whether the stage that touched it ends with a check |
| `allowForce` | `false`, `true` | whether `--force` may take it whole |

Rules form a tree: an `absorbed` file belongs to the deepest `anchor` whose scope covers it, and a child carves its
territory out of its parent. Where the template's rules and a team's local file name the same path, the stricter
value wins on each atom separately - a team may tighten `allowForce` without restating `impact`.

A rule may carry a resolver for what an atom cannot express. It answers two questions: `getScope(self, repo)`, which
other files belong to this stage's batch, and `compareTo(self, other, repo)`, which of two files goes first. The
resolver runs with fewer rights than the tool - no disk, no network, no process, no environment, no clock - over the
three snapshots in memory. Writing and git stay in the tool.

### What bounds the order, and what only sorts it

A hard constraint is one the tool can verify: the reference graph between projects, the parent-child relation of the
rule tree, a file the template moved and the project that receives it. A soft preference is what a rule claims -
`impact`, tree position, `compareTo`. Hard constraints bound the order; soft preferences sort within those bounds. A
soft claim that contradicts a hard constraint is reported and loses, so a careless rule cannot put a consumer before
its dependency.

The tool checks the comparator's axioms. A `compareTo` that is not transitive or not antisymmetric produces an order
that looks right and is not; each resolver is tested against a set the tool generates, and a broken axiom refuses the
plan, naming the resolver and the pair.

### The plan is validated before the first merge

Every stage is built, ordered and checked in memory before a single file is written: a path neither the structure nor
the registry places stops the run with its name, the axioms hold, the graph has no cycle, and every rule that asks for
a resolver has one. Nothing is discovered halfway through a merge that could have been known at the start.

### The registry says what a file is, in the step 3.0 takes

The template ships `.dotskit/protected-files.json`; a team adds `.dotskit/protected-files.local.json`. The two are
read together, and the team's entry wins where both name a pattern.

```json
{
  "schemaVersion": 1,
  "files": [
    {
      "pattern": "Directory.Build.props",
      "class": "composable",
      "gate": true,
      "allowForce": false,
      "rationale": "Sets DisableTransitiveProjectReferences for every project under the root, including projects the template did not write."
    }
  ]
}
```

`pattern` is a path or a gitignore-style mask. `class` is one of six: `composable`, `cascading`,
`structural-aggregator`, `mergeable`, `atomic`, `opaque`. `gate` says the stage that touched the file ends with a
check. `allowForce` says whether `--force` may take it whole. `rationale` is why the file is on the list.

The schema is open: a property the tool does not know is ignored, and a class it does not know reads as `opaque`.

### The tool says what to do about that kind of file

The registry states the class. The strategy is the tool's, in code, keyed by the class - and by the type of a file
the class does not describe, as `.csproj`:

| Class | How it cuts the solution into nodes | What may be done when it breaks |
|---|---|---|
| `composable` | acts on every project below it: the first stage | an exact repair where determinable, a question where not |
| `structural-aggregator` | states the build graph a stage runs: the tool writes it, the projects it lists merge in parts of their own | the structural command, `dotnet sln` |
| `cascading` | no cut of its own; breaks no build | nothing: the conflict is a person's |
| `mergeable` | a file of its own | nothing |
| `atomic` | no cut, no line-by-line merge | a stop, never a repair |
| `opaque` | the cut of the general rule | nothing; the reason is named |

The strategy table is not in the registry on purpose. A team that can write the strategy can write a wrong one, and
4.0 is where that becomes possible on purpose, behind resolvers that run with fewer rights than the tool.

### Stages derive from the structure

Every changed path belongs to a stage, and the structure decides which:

- a path in a project - the project's files are one stage, and the `<ProjectReference>` graph orders projects - a
  project after the projects it references, so a dependency is merged and checked before the project that needs it;
- a solution file is no part of the order: the tool writes it, the projects it lists change in their own parts -
  every solution the registry names `structural-aggregator`, whatever its folder, not `All.sln` alone;
- a file the structure does not place - `src/Directory.Packages.props`, a file of `src/package-versions` - takes
  the place its class gives: `composable` in the first stage, because everything below depends on it;
- a path neither the structure nor the registry places stops the run, named, before anything is merged.

Coverage is checked before the first merge: the nodes hold the whole diff.

### The nodes

Both sides of the template are generated - the base the solution came from and the target it goes to - and the
registry is read from the target. The plan is a graph of nodes: a node holds its own paths, its `gate` and its
children, and a node with no paths of its own is legal - it holds children only, and it is where files that merit no
node land between two large ones. Five projects of a service are five children of the service's node: they merge
without a build between them, and the node closes with one adaptation, one build and one commit.

`shared` is the first node of the order, not the root of the tree, and every root project node gets an implicit edge
from it. A project cannot restore while `Directory.Packages.props` and `Directory.Build.props` are behind: a new
`.csproj` asks for a version the central file has not declared yet.

The run is a state machine over the nodes, not a loop over a list. `Merging` → `Adapting` → `Checking`, and out of
`Checking` either `Committed` on green or `Advising` on red - the inferred repairs run inside the check, so the
journal never holds a state for one. Two states leave the machine and are re-entered from the journal: `PausedOnGate`
into `Checking` and `Conflicted` into `Adapting` once the conflicts are resolved. A run with an upgrade in progress
resumes on its own, reading the progress from the manifest; `--continue` is the flag that says so.

1. **Merge** the node into the tree.
2. **Adapt to the version.** On every node, green or red: the repairs the template's own move of a type determines
   (a project reference, a using, a fully qualified name), the version a project declares into the central file,
   `dotnet sln` for the graph. This is knowledge, not inference - the map comes from the two generated outputs - so it
   runs without a question, and before the build, which would fail on a break the tool already knows how to fix. It
   is not a compensation: compensating answers a failure, and adapting answers the version.
3. **Check**: build the solution.
4. **Compensate what is inferred.** A build error names a type, not the project that declares it. The repair is
   inferred from the index of types and may be wrong - the name declared in two projects, a type reached through a
   generated file, a reference that would close a cycle. Each such repair is offered with its inference named, and
   lands as a commit of its own that reverts on its own. A stage may hold several registry files, so the failures of
   one build may call for several repairs: they run one after another, the most certain first, each followed by a
   build, so what helped is known and the last one can be reverted alone. Where one failure fits two repairs, the one
   whose knowledge is exact wins over the one that infers.
5. **Advise.** What neither knowledge nor inference covers is said as a known hint - "comment this line out and the
   error goes away" - for a person to take.
6. **Stop, or go on.** Green: commit the node, next one. Red past step 5: `pausedOnGate`, the tree keeps what was
   written, and a person works between nodes.

Adaptation, the check and the inferred repair ask the node's strategy, so the engine knows neither `.csproj` nor
`Directory.Packages.props`; that is what keeps a branch on a node's name out of it.

Between nodes a person commits what the fix needs. The tool treats those commits as legal history: a moved `HEAD`
is no error, and `--continue` takes the next stage over them.

A stage names the registry files it held when the check fails. One stage can hold several, each with its own reach,
and a person looking at a red build needs to know that `Directory.Build.props` and `src/Directory.Packages.props`
were merged together before they start guessing where the break came from.

### Two invariants

**`allowForce: false` is honoured.** Such a file keeps its conflict however `--force` was passed, and the output
names it with its `rationale`. The flag takes the template's side of a conflict, and taking a file whole whose merge
reaches the whole solution settles nothing.

**A red check does not roll back.** The run stops in `pausedOnGate`, recorded in the manifest, and the tree keeps
what was written. `--continue` checks three things first: no merge is open, the manifest's upgrade state is intact,
and the check now passes. A merge that stops at conflicts records the files it left in `inConflict`, so the run after
the resolution says what is left of that set rather than starting the count over.

### The bridge to 4.0

3.0 puts the facts about files into the registry and keeps the strategies in the tool. 4.0 keeps the engine as it
is - the same loop, the same order, the same plan - and generalizes the classes into atoms: `schemaVersion 2` states
`impact`, `stage`, `merge`, `gate` and `allowForce` as five independent properties, and a class becomes a preset of
them. A resolver is added only where an atom cannot express the answer. The core stops knowing formats and
structures; it orders and merges nothing differently. The properties of version 2 are absent from version 1 rather
than shaped differently, so a solution never migrates a format.

What 4.0 makes total is the derivation itself. In 3.0 a stage is derived from the registry and the structure, but
the code still decides a few things by name. In 4.0 the cutting of the tree into nodes is a result of the atoms and
the tree alone - deterministic, with no branch on a name anywhere, and the same plan for the same two snapshots.

The order is forced: the atoms of version 2 have nothing to replace until version 1 states what a file is and the
nodes are derived from it. #269 is this ADR; #270 is the version that takes the knowledge out of the binary.

## Consequences

- A new file with a wide blast radius enters the tool by one registry entry and one strategy; the template's CI
  fails when a shipped file has no entry.
- `--force` stops being a blanket. A solution that relied on it taking a global file whole now gets a conflict.
- An upgrade stops mid-run and resumes later, after a person's commits.
- The plan validates coverage before the first merge, so an unclassified file costs nothing.
- The tool is more careful with a newer template's registry than it needs to be: an unknown class is `opaque`.

## Alternatives

**Strategies in the registry now.** Rejected for 3.0: a team can write a wrong strategy, and nothing would bound its
order. 4.0 takes that risk on purpose, with resolvers in a sandbox, axioms checked by the core and the plan
validated in memory.

**A hardcoded list of global files in C#.** Rejected: the list is a fact about the template's output and belongs
beside it, where a team adds its own hubs without a fork of the tool - and where it can carry a `rationale` for a
person reading a conflict.

**Rolling the run back on a red check.** Rejected: it loses the place the run reached and leaves nothing to fix.
