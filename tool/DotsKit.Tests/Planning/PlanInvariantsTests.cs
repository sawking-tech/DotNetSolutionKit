using DotsKit.Planning;

namespace DotsKit.Tests.Planning;

/// <summary>
/// Exhaustive finite-state/lattice verification and deterministic property-based fuzzing
/// for the upgrade planner core (<see cref="RunStateDiagram"/>, <see cref="FileStrategy"/>,
/// <see cref="UpgradeParts"/>). Zero external dependencies.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class PlanInvariantsTests
{
    private static readonly RunState[] AllStates = Enum.GetValues<RunState>();
    private static readonly FileClass[] AllClasses = Enum.GetValues<FileClass>();

    private static IEnumerable<RunState> ActiveStates() => AllStates.Where(s => s != RunState.CompensatingInferred);

    private static IEnumerable<TestCaseData> PausedToConflictedCases()
    {
        foreach (var fromOutside in new[] { false, true })
        {
            foreach (var node in new string?[] { null, UpgradeParts.Shared, "Orders" })
            {
                yield return new TestCaseData(fromOutside, node);
            }
        }
    }

    [TestCaseSource(nameof(PausedToConflictedCases))]
    public void RunStateDiagram_ExhaustiveSafety_ForbidsDualPausedAndConflicted(bool fromOutside, string? node)
    {
        var plan = StoredPlan.Of([new PlanNode(UpgradeParts.Shared, ["a"], []) { Gate = true }], "4.0.0")
            .At(RunState.PausedOnGate, UpgradeParts.Shared);

        RunStateDiagram.Allows(RunState.PausedOnGate, RunState.Conflicted, fromOutside, plan, node)
            .ShouldBeFalse($"PausedOnGate -> Conflicted must never be allowed (fromOutside={fromOutside}, node={node})");
    }

    [Test]
    public void RunStateDiagram_ExhaustiveSafety_NeverSkipsAdvisingBeforePausedOnGate()
    {
        var plan = StoredPlan.Of([new PlanNode(UpgradeParts.Shared, ["a"], []) { Gate = true }], "4.0.0")
            .At(RunState.Checking, UpgradeParts.Shared);

        var reachableWithoutAdvising = Reachable(RunState.Checking, banned: RunState.Advising, allowOutside: true, plan);
        reachableWithoutAdvising.ShouldNotContain(RunState.PausedOnGate,
            "every path from Checking to PausedOnGate must pass through Advising");
    }

    [TestCaseSource(nameof(ActiveStates))]
    public void RunStateDiagram_ExhaustiveLiveness_EveryActiveStateCanReachCommitted(RunState state)
    {
        var plan = StoredPlan.Of([new PlanNode(UpgradeParts.Shared, ["a"], []) { Gate = true }], "4.0.0")
            .At(state, UpgradeParts.Shared);

        var reachable = Reachable(state, banned: null, allowOutside: true, plan);
        reachable.ShouldContain(RunState.Committed, $"state {state} must have a valid path to Committed via --continue");
    }

    [Test]
    public void FileStrategy_OfNode_ExhaustiveLatticeAxioms_HoldForAllPairsAndTriples()
    {
        static ProtectedFile Entry(FileClass c) => new("p", c, Gate: false, AllowForce: false, "r");

        // Idempotence: 6/6
        foreach (var a in AllClasses)
        {
            FileStrategy.OfNode([Entry(a), Entry(a)]).ShouldBe(FileStrategy.OfNode([Entry(a)]));
        }

        // Commutativity: 36/36
        foreach (var a in AllClasses)
        {
            foreach (var b in AllClasses)
            {
                FileStrategy.OfNode([Entry(a), Entry(b)]).ShouldBe(FileStrategy.OfNode([Entry(b), Entry(a)]),
                    $"OfNode must be commutative for ({a}, {b})");
            }
        }

        // Order-invariance over all 216 triples
        foreach (var a in AllClasses)
        {
            foreach (var b in AllClasses)
            {
                foreach (var c in AllClasses)
                {
                    var expected = FileStrategy.OfNode([Entry(a), Entry(b), Entry(c)]);
                    FileStrategy.OfNode([Entry(c), Entry(b), Entry(a)]).ShouldBe(expected);
                    FileStrategy.OfNode([Entry(b), Entry(c), Entry(a)]).ShouldBe(expected);
                }
            }
        }

        // TODO(ADR-010:140): Decide whether Atomic (Never) should dominate Composable/StructuralAggregator (Exact)
        // when both share a node, or whether NodeCompensationTests.AnAtomicFileMakesTheNodeNever_UnlessARepairStandsBeside
        // remains the intended contract.
    }

    [Test]
    public void UpgradeParts_Nodes_PrunesEmptyProjectPartsAfterSplitWholeHoisting()
    {
        string[] paths =
        [
            "src/Directory.Packages.props",
            "src/common/ST.Demo.Common/ST.Demo.Common.csproj",
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Api/Program.cs",
        ];

        var nodes = UpgradeParts.Nodes(
            paths,
            knownWide: _ => true,
            classOf: p => p.EndsWith(".props", StringComparison.Ordinal) || p.EndsWith(".csproj", StringComparison.Ordinal)
                ? FileClass.Composable
                : FileClass.Mergeable);

        nodes.Select(n => n.Name).ShouldNotContain("common/ST.Demo.Common",
            "a project whose only changed file was hoisted into shared must not remain as an empty stage");
        nodes.ShouldAllBe(n => n.Paths.Count > 0 || n.Children.Count > 0);

        // TODO(plan-cut.md:133-139): Group independent parts of the same DAG level into composite antichain stages
        // to reduce stage/build count from O(|V|) to O(depth), and decouple src/package-versions/*.props from shared
        // so major package bumps (e.g. Swashbuckle 9->10 in Framework.OpenApi) merge with their consuming module.
    }

    [Test]
    public void UpgradeParts_Nodes_DeterministicFuzzOver200RandomDags_HoldsAllPlanInvariants()
    {
        var rng = new Random(42);
        for (var trial = 0; trial < 200; trial++)
        {
            var projectCount = rng.Next(2, 10);
            var projectNames = Enumerable.Range(0, projectCount).Select(i => $"common/Mod{i}").ToList();
            var serviceCount = rng.Next(1, 4);
            var serviceNames = Enumerable.Range(0, serviceCount).Select(i => $"Svc{i}").ToList();

            var paths = new List<string> { "src/Directory.Packages.props" };
            foreach (var proj in projectNames)
            {
                var folder = "src/" + proj;
                paths.Add($"{folder}/{proj.Split('/')[1]}.csproj");
                if (rng.Next(2) == 0)
                {
                    paths.Add($"{folder}/Code.cs");
                }
            }

            foreach (var svc in serviceNames)
            {
                paths.Add($"src/services/{svc}/{svc}.Api/{svc}.Api.csproj");
                paths.Add($"src/services/{svc}/{svc}.Api/Program.cs");
            }

            var refs = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
            for (var i = 0; i < projectNames.Count; i++)
            {
                var deps = new HashSet<string>(StringComparer.Ordinal);
                for (var j = 0; j < i; j++)
                {
                    if (rng.Next(3) == 0)
                    {
                        deps.Add(projectNames[j]);
                    }
                }

                refs[projectNames[i]] = deps;
            }

            FileClass ClassOf(string p) => p.EndsWith(".props", StringComparison.Ordinal) || (rng.Next(5) == 0 && p.EndsWith(".csproj", StringComparison.Ordinal))
                ? FileClass.Composable
                : FileClass.Mergeable;

            var classes = paths.ToDictionary(p => p, ClassOf, StringComparer.Ordinal);
            var nodes = UpgradeParts.Nodes(paths, knownWide: _ => true, references: refs, classOf: p => classes[p]);

            var allPlaced = nodes.SelectMany(n => n.Paths.Concat(n.Children.SelectMany(c => c.Paths))).ToList();
            allPlaced.Count.ShouldBe(paths.Count, $"trial {trial}: plan must not duplicate or lose paths");
            allPlaced.ToHashSet(StringComparer.Ordinal).SetEquals(paths).ShouldBeTrue($"trial {trial}: exact path coverage");

            foreach (var node in nodes.Where(n => n.Name != UpgradeParts.Shared))
            {
                (node.Paths.Count > 0 || node.Children.Count > 0)
                    .ShouldBeTrue($"trial {trial}: non-shared node '{node.Name}' must not be empty");
            }

            var indexOf = nodes.Select((n, idx) => (n.Name, idx)).ToDictionary(x => x.Name, x => x.idx, StringComparer.Ordinal);
            foreach (var (part, deps) in refs)
            {
                if (!indexOf.TryGetValue(part, out var partIdx))
                {
                    continue;
                }

                foreach (var dep in deps)
                {
                    if (indexOf.TryGetValue(dep, out var depIdx))
                    {
                        depIdx.ShouldBeLessThan(partIdx, $"trial {trial}: dependency {dep} must precede {part}");
                    }
                }
            }

            var shuffled = paths.OrderBy(_ => rng.Next()).ToList();
            var permutedNodes = UpgradeParts.Nodes(shuffled, knownWide: _ => true, references: refs, classOf: p => classes[p]);
            permutedNodes.Select(n => n.Name).ShouldBe(nodes.Select(n => n.Name), $"trial {trial}: plan order must be permutation-invariant");
        }
    }

    private static HashSet<RunState> Reachable(RunState start, RunState? banned, bool allowOutside, StoredPlan plan)
    {
        var seen = new HashSet<RunState> { start };
        var queue = new Queue<RunState>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var next in AllStates)
            {
                if (next == banned || seen.Contains(next))
                {
                    continue;
                }

                if (RunStateDiagram.Allows(cur, next, allowOutside, plan, UpgradeParts.Shared))
                {
                    seen.Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        return seen;
    }
}
