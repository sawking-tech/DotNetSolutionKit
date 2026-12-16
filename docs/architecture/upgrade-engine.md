# The upgrade engine

How `dotskit upgrade` builds a plan and carries it out, step by step. The decision behind it is ADR-010; this page
is the mechanics.

## The shape

Four patterns, each doing one job, from the outside in:

| Pattern | Job | In the tool |
|---|---|---|
| Strategy | what to do for a kind of thing | how a file cuts the plan; how a conflict is settled; which repair applies; how the code is laid out; where a release comes from |
| Builder | assemble the plan by named steps | `PlanBuilder`: `From(base)` → `To(target)` → `WithRegistry` → `Split` → `Covered` → `Build`, where `Split` derives the nodes and their order together |
| Graph, as a composite | the plan itself: nodes with children, ordered by the reference graph | a node is a name, its paths, its `gate` and its children; a cycle in the graph refuses the plan before any write |
| Persistent saga | carry the plan out across steps, failures and restarts | a state per step, a compensation per node, and a journal on disk so a run continues after the process dies |

The engine's own code names no file format and no folder: the structure reads two facts of the layout and no more -
a project is a folder holding a `.csproj`, and a service is a folder under `src/services`. A format enters it as a
registry entry (Phase 0) and a strategy (the class), and a path enters a node through the graph (Phase 1).

The three inputs are the template's output for the version the solution came from (the base), its output for the
version the upgrade goes to (the target), and the registry merged from the template's file and the team's
`.dotskit/protected-files.local.json`. Everything else - the nodes, their order, the checks - is derived from those
and the solution's tree.

Three things are kept apart:

- the **registry** says what a file is: `pattern`, `class`, `gate`, `allowForce`, `rationale`;
- the **strategy** says what the tool does with a class: how the file cuts the plan, what a break in it may be
  repaired with. It sits in the tool, keyed by the class the registry states;
- the **saga** merges a node, compensates, checks, and moves on.

A node is a name, a list of paths, a `gate` and its children. A path is a file; the structure groups the files under
a project folder into that project's node. A node with no paths of its own is legal: it holds children only, and it is where files that merit no stage
of their own land between two large ones.

### The saga

The run is a state machine over nodes, not a loop over a list.

```
[the journal is created in Merging]
   │
   ▼
[Merging] ──(conflict)──► [Conflicted] ──(the merge committed)─────┐
   │                                                               │
 (clean)                                                           │
   │                                                               │
   ▼                                                               │
[Adapting] ◄───────────────────────────────────────────────────────┘
   │  the node's strategy: versions into the central file for shared,
   │  project references for a service node
   ▼
[Checking] ◄──────────────────(a run after a pause)─────── [PausedOnGate]
   │  gate: a node holding a file the registry gates is built, and the last node always
   │  the inferred repairs run inside this state - apply, build, commit, next - and the
   │  journal stays in Checking for all of them
   ├──(green)──► [Committed] ──(the next node)──► [Merging]
   │
   └──(red)──► [Advising] ──► [PausedOnGate]
```

`Adapting` runs on every node, green or red: it applies what the version change is known to require - a `using`
rewritten by the map of moved types, a version moved into the central file, a reference the template's own move
implies. It used to be called `CompensatingKnown`, which was wrong: compensating answers a failure, and this answers
the version.

`Adapting` and `Checking` ask the node's strategy; the saga knows neither `.csproj` nor `Directory.Packages.props`.
That is what keeps `switch (node.Name)` out of the engine.

The queue of inferred repairs runs inside the check of one node - apply, build, commit, next - so the node stands in
`Checking` for all of it, and the journal never holds a state for a repair. `RunState.CompensatingInferred` is reserved
in the type and enters no transition and no plan file: a reader looking for it in a journal will not find it.

A node is checked before the next one starts when the registry gates a file it holds; the node that finishes the
upgrade is checked whatever its files say - a break found there is a break found while the upgrade is still in a
person's hands, not after every part is behind them. `--no-build` is the way out when a person wants the speed.

A transition is allowed by its state alone. `Committed` is reachable from `Checking` when the check passed, or when no
check was assigned to the node - and `--no-build` takes a paused node the same way, without checking it. Both states
that leave the machine are left by `dotskit upgrade` itself: `--continue` is accepted as the flag that says so, and
a plain run on a solution with an upgrade in progress does the same, since the run reads that progress from the
manifest. A paused node re-enters `Checking`; a merge left in conflict re-enters `Adapting` once its files are merged
and the merge committed - while files stay unmerged, any run refuses, since git holds a merge open. A conflict is
entered from whatever state the run holds when the merge stops - a merge that stops after the run moved to `Adapting`
still stops there. The one state it is never entered from is `PausedOnGate`: a run is never paused and in conflict at
once, since one state holds both.

### shared is the first node among equals

`shared` holds `Directory.Build.props` and `Directory.Packages.props`. A project cannot restore while those are
behind: a new `.csproj` asks for a version the central file has not declared yet. So `shared` is not the root of the
tree - a root would either collapse the plan into one node with one check at the end or blur what its `gate` closes -
but the first node of the order: the derivation puts it ahead of every other part, so every project node stands
after it without an edge of its own. `shared` is merged, adapted, checked (a build) and committed before any project
node starts.

The journal is the manifest plus the plan file, `.dotskit/plans/<branch>.<hash4>.json` beside it: the branch slugged
for the file name with four hex of its hash against a slug collision, so every branch of the solution keeps its own
plan and a copy of the repository carries them; a run with HEAD detached has no plan file and derives its plan on
every start. The plan file holds the nodes, the state of the run and the node that state is of - one state at a
time, so a pause and a conflict can never both be written. It belongs to the upgrade in progress: the node that
finishes the upgrade removes it. The solution's git ignores it: a 3.0 solution carries `.dotskit/plans/` in its own
ignore file, and for a solution updated from 2.x the run writes the same rule to `.git/info/exclude`, which takes
nothing of the team's and merges nowhere. The manifest keeps its `pausedOnGate` and `inConflict` beside the plan as a mirror for a person reading the
committed file, and a run that finds them without a state reads them as the state it was in. A process that dies leaves the state in the journal, and the next run
reads it instead of deriving: the same plan, the same place. `await` inside a state waits for git and for `dotnet
build`; it does not carry the state between runs, which is why the state is on disk and not on the stack.

## Phase 0: the registry

Read the template's `.dotskit/protected-files.json` from the target output, read the team's local file from the
solution, merge them. An entry of the team's under a pattern of the template's replaces it; a pattern of the team's
own is appended. The order matters: the merged list goes to git's matcher as one list of patterns, and a later line
wins, which is the rule `.gitignore` already has.

Then match every candidate path - the solution's files and the target output's - against the merged patterns. The
result is an entry for each path the registry answers for, and nothing for the rest.

Combinations:

- no registry in either place: every path gets a stage by structure, and a path the structure does not place stops
  the run;
- an entry the tool does not understand (unknown property): ignored, the rest of the entry is read;
- an entry with a class the tool does not know: read as `opaque`, which blocks `--force` and offers no repair;
- an entry with no `pattern`: the file is refused on reading, since a line decides which entry a match names and a
  dropped entry would shift every entry below it onto the wrong line.

## Phase 1: the plan

Every changed path must fall into a stage.

A path inside a project belongs to that project's stage. Projects are ordered by the `<ProjectReference>` graph: a
project goes before the projects that reference it, so a type that moved between projects arrives at its destination
before it leaves its source. A move the graph orders the other way - the destination references the source - adds no
order of its own: the graph's word stands, and two orders of one pair of projects would be a cycle of the tool's own
making. Where the graph leaves two projects unordered, the order is by path - stable, so two
runs on the same inputs give the same plan.

A solution file is no part of its own: the tool writes it by `dotnet sln`, and the projects it lists are what
changes, each in its part. So it carries no order of its own - the reference graph is the only order there is. Every
solution file the registry names as `structural-aggregator` is written that way - `All.sln`, the one of `src/common`,
a service's, the gateway's - each in its own folder, and none of them enters the template's tree to be merged.

A path the structure does not place - `src/Directory.Packages.props`, a file under `src/package-versions` - takes the
place its class gives it: `composable` in `shared`, which is the first node, because everything below depends on it.
A file that merits no stage of its own goes with the shared node, and so does a file that belongs between two large
ones: `deploy`, `.github`, `scripts` and `tests` are no node of their own. A node with no paths of its own does exist -
a service every file of which sits inside its projects.

A path neither the structure nor the registry places stops the run, with the path in the message, before any file is
written.

Every changed path is placed here, before any file is written - by the structure or the registry - and a path
neither places stops the run with its name in the message. The nodes are built from the files of the solution and of
the target's output alike, so a file either of them holds is never left unplaced.

The plan is then written down, outside the manifest, and every later run of the same upgrade reads it instead of
deriving again. A file that appears after the first run, a registry that changes, or a tree a person edited between
stages therefore cannot move a path to another stage or change the order.

Combinations:

- a stage with no registry file in it: the ordinary merge; it is merged and committed without a build, and a break it brings is named by the next stage that is gated, or by the last one, which is always checked;
- a stage with several registry files: they merge together, and the check that follows covers all of them; the output
  names them when the build fails;
- a file of an `atomic` class: the tool states no merge of its own for it, only that no repair is offered - the cautious reading of a class the tool knows nothing about;
- a stage whose every path the template deleted: its merge deletes them, and the stage closes as any other does.

## Phase 2: the loop

For each stage, in the plan's order:

**2a. Merge.** The stage's paths are brought from the target into the solution by the three-way merge. A file the
team changed and the template changed is merged by the style driver. A conflict is left marked, and its path is
recorded.

**2b. Adapt to the version.** Before the build, on every node:

- a project reference the template's own move of a type implies - added to the project that receives the type,
  removed from the one that loses it;
- a `using` and a fully qualified name rewritten to the type's new namespace;
- a version a project declares moved into `src/Directory.Packages.props` (NU1008);
- the build graph updated by `dotnet sln` for the projects the stage added or removed.

The map of moves is read from the two template outputs, so the answer is determined: either the map names a
destination or it names none, and on none the file is left alone. Nothing here asks a question.

**2c. Check.** Build `All.sln` - the one solution that holds every project of the tree.

**2d. Compensate what is inferred.** A build error names a type, not the project that declares it. Two repairs read
from that name. Where the template moved the type, the map of moves answers: the using goes to the namespace the type
lives in now, and the project takes the reference of its new home - determined, not inferred. Where nothing moved -
a solution whose sight of the shared code was cut by a flag like `DisableTransitiveProjectReferences` - the index of
the solution's own types answers: the one project that declares the name is its home, and the repair is that
reference and the using beside it.

The inferred repair may be wrong: a name declared in two projects, a type reached through a generated file, a
reference that would close a cycle. A name with two homes and a wiring that closes a cycle are dropped before the
question, so what a person is asked about is one reference per project, not one per error, and never a wiring that
makes two projects depend on each other. The question names its inference.

Each such repair is offered with the inference named, and lands as a commit of its own. A stage may hold several
registry files, and one build may report failures of several kinds, so several repairs may apply. The repairs one build
yields are applied together, one commit per round, and a build follows each round: a revert of the round leaves the
rounds before it in place.

A partial repair is a result: a build that goes from hundreds of errors to a dozen is kept, and the remainder is
named.

**2e. Advise.** What neither knowledge nor inference covers is said as a known hint - comment this line out, the
error goes away - for a person to take. A type the template deleted is said by its name with the two honest ways
out - keep a compatibility copy beside the solution's own code, or take the template's replacement - one line per
name, and the build's errors point at the files that use it.

**2f. Stop or go on.** Green: commit the stage, next one. Red after 2e: `pausedOnGate` in the manifest, the tree
keeps what was written, and the run ends with the files still in conflict and the errors by project.

## Phase 3: conflicts

A merge that leaves files in conflict ends the stage there. The manifest records the set in `inConflict`. The next
run, after a person resolves some or all of it, opens by saying what is left of that set and names each file still
unmerged - the count does not start over.

The stage is not taken again until `--continue`, and `Done` takes it only once its merge is committed.

## Phase 4: resume

`--continue` checks three things before the next stage:

- no git merge is open;
- the manifest's upgrade state is intact - a pause on a part the upgrade does not have, or on one already done, is
  refused on reading;
- the check passes now.

A moved `HEAD` is no error. A person's commits between stages are legal history: the stage merges over them.

If the check still fails, the pause stays where it was, and nothing is taken back.

## What each outcome looks like

| Situation | Output | Exit code |
|---|---|---|
| stage merged, builds | `Written; the solution builds.` | 0 |
| stage merged, build fails | the registry files the stage held, with their reasons; the errors by project; how to go on | 1 |
| stage left files in conflict | the count, each path, the reason for a registry file, how to go on | 2 |
| a path no stage holds | the path, before anything is written | 1 |
| `--force` on a file with `allowForce: false` | the path and its `rationale` among the conflicts | 2 |
| the registry cannot be read | the file and what to do | 1 |

## Component architecture and execution flow

### DI layers and module layout (`tool/DotsKit`)

```mermaid
flowchart TD
    Program["Program (CLI entry)"] --> DI["DotsKitServiceCollectionExtensions (UpgradeServices)"]
    DI --> Commands["Commands (New, Init, Upgrade, PlanExecution)"]

    subgraph Core["Core / Planning"]
        Planner["Planner"]
        Factory["IPlanBuilderFactory -> PlanBuilder"]
        Validator["PlanValidator + FileAtoms"]
        Saga["UpgradeSaga"]
    end

    subgraph Generation["Generation"]
        Cache["CachedStaging (outputs/)"]
        Staging["Staging (hive clone + parallel services)"]
        Template["DotnetNewTemplate + TemplateSource"]
    end

    subgraph Execution["Merging & Solutions"]
        Merge["GitTemplateMerge + StyleMergeDriver"]
        Solutions["SolutionProjects (InTree) + ReferenceRepair"]
    end

    subgraph Infra["Diagnostics & Io"]
        Diag["JsonLinesFileLoggerProvider + LoggingTerminal"]
        Io["ProcessRunner + ISdkChecker + IRunWorkspace"]
        Http["IHttpClientFactory + TransientHttpRetryHandler"]
    end

    Commands --> Planner
    Commands --> Saga
    Planner --> Factory
    Factory --> Cache
    Factory --> Validator
    Cache --> Staging
    Staging --> Template
    Commands --> Merge
    Commands --> Solutions
    Template --> Http
    Template --> Io
    Merge --> Io
    Commands --> Diag
```

### Persistent saga state machine (`UpgradeSaga`)

```mermaid
stateDiagram-v2
    [*] --> Merging
    Merging --> Conflicted : git merge leaves conflicts
    Merging --> Adapting : clean merge
    Conflicted --> Adapting : --continue (conflicts resolved)
    Adapting --> Checking : gated node
    Adapting --> Committed : ungated node
    Checking --> Committed : dotnet build green
    Checking --> Advising : dotnet build red
    Advising --> Checking : repair applied
    Advising --> PausedOnGate : unresolvable errors
    PausedOnGate --> Committed : --continue (build green)
    Committed --> [*]
```

### Single upgrade step sequence

```mermaid
sequenceDiagram
    participant CLI as UpgradeCommand
    participant PB as PlanBuilder
    participant CS as CachedStaging
    participant PV as PlanValidator
    participant EX as PlanExecution
    participant RR as ReferenceRepair

    CLI->>PB: From() + To()
    par Concurrent staging
        PB->>CS: BuildAsync(base manifest)
        PB->>CS: BuildAsync(target manifest)
    end
    PB->>PV: Validate(plan, registry)
    PV-->>CLI: Plan (1-to-1 coverage verified)
    CLI->>EX: Execute stage (git 3-way merge + StyleMergeDriver)
    EX->>RR: Adapt ProjectReferences, usings, All.sln
    RR-->>CLI: Build gate / commit stage
```

See [Upgrade engine benchmarks](benchmarks.md) for cross-version and per-module timings.
