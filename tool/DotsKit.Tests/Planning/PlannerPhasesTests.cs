using DotsKit.Core.Planning;
using DotsKit.Generation;
using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Solutions;

namespace DotsKit.Tests.Planning;

/// <summary>The step of a command broken into its phases, named by the engine's page, with the time each took.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class PlannerPhasesTests
{
    [Test]
    public async Task Should_Time_EachPhase_OfThePlan_ByTheEnginePagesNames()
    {
        var had = Environment.GetEnvironmentVariable("DOTSKIT_PHASES");
        Environment.SetEnvironmentVariable("DOTSKIT_PHASES", "1");
        try
        {
            var lines = new List<string>();
            var planner = new Planner(new Staging(), new Renames(), new IgnoredFiles(), Repair(), new IgnoreRules(), new Style(), new Patterns(),
                new ConsoleTerminal(), phases => lines.Add(phases));

            await planner.BuildAsync(Folders.NewTemp("plan-phases"), null, new Manifest { Template = "3.0.0-rc", Solution = ["-N", "ST"], Services = [["-S", "Orders"]] },
                new MergeMode(false, false), CancellationToken.None);

            lines.ShouldHaveSingleItem();
            var phases = lines[0].Split("; ", StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(' ')[0]).ToList();
            phases.ShouldBe(["From", "To", "WithRegistry", "Split", "Covered", "Build"]);
            lines[0].ShouldMatch(@"^From \d+ ms; To \d+ ms; WithRegistry \d+ ms; Split \d+ ms; Covered \d+ ms; Build \d+ ms$");
        }
        finally
        {
            Environment.SetEnvironmentVariable("DOTSKIT_PHASES", had);
        }
    }

    [Test]
    public async Task Should_SkipQuarantine_ForBaseVersion_AndEnforceIt_ForTargetVersion()
    {
        var staging = new Staging();
        var planner = new Planner(staging, new Renames(), new IgnoredFiles(), Repair(), new IgnoreRules(), new Style(), new Patterns(), new ConsoleTerminal());
        var current = new Manifest { Template = "3.0.0", Solution = ["-N", "ST"], Services = [["-S", "Orders"]] };
        var next = current with { Template = "3.0.1" };

        await planner.BuildAsync(Folders.NewTemp("plan-quarantine"), current, next, new MergeMode(false, false), CancellationToken.None);

        staging.Calls.ShouldContain(("3.0.0", false));
        staging.Calls.ShouldContain(("3.0.1", true));
    }

    private sealed class Staging : IStaging
    {
        public List<(string Template, bool EnforceQuarantine)> Calls { get; } = [];

        public Task<string> BuildAsync(Manifest manifest, bool withSolutionFile, CancellationToken ct, bool enforceQuarantine = true)
        {
            lock (Calls)
            {
                Calls.Add((manifest.Template, enforceQuarantine));
            }

            return Task.FromResult(Folders.NewTemp("plan-phases-staging"));
        }
    }

    private sealed class Renames : IRenames
    {
        public Task<IReadOnlyDictionary<string, string>> FindAsync(string baseDir, string newDir, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
    }

    private sealed class IgnoredFiles : IIgnoredFiles
    {
        public Task<IReadOnlySet<string>> InAsync(string root, CancellationToken ct) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
    }

    private static ReferenceRepair Repair() => new(new RepairWriter(), new Builder(), new SolutionTypesOnDisk());

    private sealed class Builder : IBuilder
    {
        public Task<ProcessResult> BuildAsync(string root, CancellationToken ct) => Task.FromResult(new ProcessResult(0, "", ""));
    }

    private sealed class IgnoreRules : IIgnoreRules
    {
        public Task<IgnoreDecision> DecideAsync(string root, string to, string from, IReadOnlyList<string> candidates, CancellationToken ct) =>
            Task.FromResult(IgnoreDecision.None);
    }

    private sealed class Style : IStyleFormat
    {
        public int Formatted => 0;

        public Task<string> LaidOutAsync(string root, string tree, IReadOnlyCollection<string> paths, CancellationToken ct) => Task.FromResult(tree);
    }

    private sealed class Patterns : IGitPatterns
    {
        public Task<IReadOnlyList<PatternMatch>> MatchAsync(string root, IReadOnlyList<PatternFile> files, IReadOnlyList<string> candidates, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatternMatch>>([]);
    }
}
