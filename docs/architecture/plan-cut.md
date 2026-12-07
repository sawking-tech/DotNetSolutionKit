# The plan's cut: layers of influence over the project graph

**Status:** Draft, 2026-12-07; refines the derivation of ADR-010 and the
[upgrade engine](upgrade-engine.md) page with the concrete algorithm

**Author:** Vladimir Savkin, the creator of DotNetSolutionKit

## The shape of the algorithm: layers, not one cut

The csproj graph's strata - the algorithm the rest of this page details - is one layer of
influence. The general algorithm composes layers, each a transformation of the plan the
previous layers hold; a layer may add a stage, refine the order inside stages, or annotate
how a file merges. No layer edits another's decision - it refines. The composition is
deterministic and its order is fixed:

```
L1  the structure     the project graph from the .csproj items: services contracted
                      into supernodes, the levels of the contracted graph are the
                      stages, a file joins its project's stage
L2  the registry      each wide-blast file's class acts on the cut the structure made:
                      composable hoists its file into the front stage; structural-
                      aggregator states the order inside a stage (its solution file's
                      project list) and is written, never merged; cascading and
                      mergeable annotate the merge of their stage; atomic marks its
                      file whole-or-stop; opaque leaves the cut alone
L3  the kinds         every part whose paths are all Add pulls to the additions stage -
                      an addition conflicts with nothing, and the graph's word on where
                      it would have gone delays files that cannot conflict
L4  the moves         the moves index adds edges (old home after new home) and clusters
                      the parts a move connects - the edges re-stratify the stages the
                      layers above built
L5  the assertion     the coverage of the diff is asserted over the composed plan, and
                      the deletions are named before anything is written
```

A file type the template gains tomorrow enters as one strategy of L2 - a transformation of
the layers, never a change of the engine (ADR-010's split: the registry says what a file is,
the tool says what a class does). The engine knows L1 and L5; the strategies of L2-L4 sit
keyed by the class and the diff, and the proof of the composed plan is the proof of each
layer against the criteria plus the composition's own invariant: **a layer may add a stage,
refine an order, or annotate a merge - it may not move a path against an edge a previous
layer laid** (a violation is a cycle of the tool's own making, named and dropped).

## One layer in full: the csproj graph

## What the tool sees

No product knowledge. Five facts, all mechanical:

1. **The project graph** - every `.csproj` of the solution and of the next output, the
   `ProjectReference` items between them, each edge directed A → B, A uses B.
2. **The diff's kinds** - every changed path as Add (the next output has it, the solution
   does not), Update (both have it), Delete (only the solution has it).
3. **The moves index** - each old path paired with its new one, from git's rename detection
   between the two outputs.
4. **The file hierarchy** - a project is a folder holding a `.csproj`; a service is a folder
   under `src/services`; a file belongs to the deepest project folder above it.
5. **The registry** - what a file is (its class, its gate, its `allowForce`), the team's word
   beside the template's.

Everything below derives from these five; no name, no product term, no folder special-cased.

## The algorithm

```
step 0  shared         files no project holds + the wide-blast files the registry
                       hoists (Split.Whole). Outside the graph: a project cannot
                       restore while the central files are behind, so this stage is
                       the precondition of every stage after it.

steps 1..k  levels      the parts by the levels of the graph, the moves' edges among
                       them: a part that uses another comes after it, an addition where
                       its dependencies put it (C3 beats C4 - the model proves an
                       addition below the part it uses cannot precede it). After each
                       stage's merge the repair of the map of moved types rewrites the
                       usings and the references of everything merged so far -
                       determined, from the two outputs, before the check.

step k+1  services     the team's own code, each service a node, its projects the
                       node's children in the order their references state. The
                       services order among themselves by the same reference edges:
                       a service whose project another service's project uses comes
                       before that one.

last      the check    the whole tree builds and the tests run: the diff is fully
                       placed, nothing of it waits.
```

### How the stages derive

1. Contract the graph: a service folder's projects collapse into one node - they merge as
   one, so they order as one. The edges between the projects of two services become edges
   of the services; the edges to the shared code become edges of the service.
2. Level every node: `level(x) = 0` when x uses nothing that is in the graph; else
   `1 + max(level(u))` over the nodes x uses. A level is an antichain - no edge joins two
   nodes of one level, so a level merges with no order inside it.
3. The move edges join the graph where they do not contradict it (a contradiction is a cycle
   of the tool's own making, and the structure's word stands - ADR-010).
4. The stages are the levels by ascending number, shared at the front; an addition rides
   its dependency level like everything else - its place in the graph is not given up.
5. A deleted project - every path of it Delete - is no node; its files leave at the level of
   its last user, read from the graph the base states. Until the user's reference is
   rewired, the project exists; after it, the deletion costs nothing.
6. A node's children - a service's projects - order by the project-level graph the same way
   the nodes do: a project before the projects that use it, by name among the ready.

## The criteria, and the proof against them

| # | Criterion | Statement |
|---|---|---|
| C1 | restore before compile | no project node precedes the central files its restore reads |
| C2 | arrival before departure | no stage takes a type out of a home whose copy arrived in a later stage |
| C3 | reference before user | a project merges before any project that references it |
| C4 | an addition conflicts with nothing | a path of kind Add meets no team's edit, by the kinds' own definition |
| C5 | determinism | the same three inputs give the same plan; the only tiebreak is the name |
| C6 | every prefix compiles | after any prefix of stages, the tree the gates build is green |

*Lemma 1 (antichain).* One level holds no edge: an edge from level i to level j with
`j >= i` contradicts the level function. So a level is one stage with no order inside it.

*Lemma 2 (C6).* Every edge runs from a higher level to a lower one. After any prefix, a node
of a merged level has on place everything it uses (lower levels merged first); a node of an
unmerged level has lost nothing (its departures ride in its own level). The deletions sit at
their last user's level - until then the project is whole. So the tree of every prefix
compiles.

*Theorem (conflicts).* A conflict is a path both sides edited. The cut moves paths, it edits
none: a team-edited path meets the template's side wherever it goes, a single-sided path
takes that side silently. So the conflict count is the diff's own intersections - it is
independent of the cut, and a clean solution (the team in its own files only) carries zero.
The cut's quality is measured on C1-C6, not on conflicts.

*Optimality.* Stages are at least the number of levels: each edge crosses a stage boundary,
and one stage holds one level. They are at most the levels plus the two the algorithm adds
(shared, additions) - and the additions' hoist adds no stage, it fills step 1 with paths
whose own level-stages then shrink. Merging adjacent levels into one stage stays correct
(both are antichains and the edges between them still run forward) and trades revert
granularity for fewer commits - a policy, not a necessity. The minimum correct cut is the
levels; everything above it is policy on top.

## Where the code stands against the design

| Piece | State |
|---|---|
| shared first, wide-blast hoist | done (`UpgradeParts`, `Split.Whole`) |
| the registry's word on unplaced paths stops the run | done (`PartMap.PartOf` with `knownWide`) |
| the parts ordered by the graph, move edges included | done (`PartReferences`, `WithMoves`) |
| a service's references order the services | done 2026-12-07 (`PartReferences.Read`) |
| a node's children by the project graph | done 2026-12-07 (`UpgradeParts.ChildrenOrdered`) |
| the cut asserts every path landed | done 2026-12-07 (`UpgradeParts.Nodes`) |
| the deletions named before the merge | done 2026-12-07 (`PlanReport.ShowDeletions`) |
| the levels instead of the greedy order | done 2026-12-07 (`UpgradeParts.ByLevels`) |
| the all-Add parts hoisted to step 1 | withdrawn - the model proves an addition that depends on a part below cannot precede it (C3 beats C4); additions ride their dependency level |
| the atomic class keeps its file out of the line merge | done 2026-12-07 (`--whole` driver, routed last in the attributes) |
| a move orders the stages | done - the move is an edge (old home after new home), the levels stratify it; a cluster stage of its own would break the minimum (plan-cut.md, C2) |

## Open questions

- The granularity policy: the levels are the minimum correct cut; whether adjacent levels
  merge for fewer commits is a policy the registry may state one day, not the algorithm.
- A move whose two ends sit in one part: no stage change, the part carries both - is the
  cluster notion then per part or per pair of parts? Today: per part, which the index's
  connectivity makes the same thing.
- The atomic routing and the Heuristic withdrawal changed the compensation ladder; the
  registry's classes stay the source, the ladder keeps None / Exact / Never.

## The picture, simplified

Without the csproj strategy (only the sln's cuts): as many stages as projects - each
project its own stage, no graph, no order, no sense. With the csproj strategy: as many
stages as the graph's levels. The csproj strategy is not "one more cut" - it is the cut
that turns the count of projects into the count of levels. The other strategies are
modifiers on top of it: composable pulls its file to the front, structural-aggregator
states the order inside a stage, cascading annotates the merge. The plan is the
composition of the cuts at the points of the hierarchy where they meet, and the class is
the rule of how the cuts of one kind glue there.

## The sln and the csproj strategies are peers, not a hierarchy

The sln's strategy is not stupid and not incomplete in a way that needs fixing - it cuts
the hierarchy by the projects of the solution, and the csproj strategy completes it by
the graph's levels. They glue without a problem: the sln says "the projects of this
solution", the csproj says "the order between them", and the node is "the projects in the
graph's order". Neither is the other's master; the node is where their cuts meet, and the
class is the rule of that meeting.

## The law of the glue: the more general absorbs the more particular

Every influence file cuts at the level of its own folder and below: the sln at the
solution's projects, the csproj at the project's references, the editorconfig at the
folder's files, the build props at the root's everything. The glue is not a hierarchy of
masters - it is an absorption: the more general cut absorbs the more particular one at the
point where they meet. The build props' cut (the root) absorbs the packages props' cut
(src/) into one shared node; the sln's cut (the solution) absorbs the csproj's cut (the
project) into one node's order; the csproj's cut (the project) absorbs the editorconfig's
cut (the folder) into one merge's annotation. No cut is the master of another; each is
absorbed by the more general at the point of meeting, and the plan is the tree of these
absorptions.

## The model: a finite automaton

The plan is a finite automaton: states are sets of merged parts, transitions are merges of
the next part, and the transition's condition is the graph and the diff's kinds. The model
(`plan-automaton.py`) proves: no unreachable states, no cycles, every path from the start
to the end is a valid plan, and the number of stages is minimal (the depth of the graph).
A part whose dependencies are all merged can merge next - the automaton's transitions are
the topological orders of the graph, and the minimal plan is the longest chain of
dependencies.

## The model, working

`plan-automaton.py` and `plan-generator.py` carry the model: the generator takes the
tool's inputs (projects with their references, the diff's kinds, the moves index) and
outputs the dependency levels of the graph - the minimal valid plan, proved. The 3.0
example proves the principle the hard way: an addition that depends on Common rides in
its dependency level, not before it - C3 beats C4, the graph's word stands over the
conflict's convenience. The model is the arbiter for every future change of the cut: a
proposal is right when the automaton's invariants hold on its plans.
