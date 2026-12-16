using System.Diagnostics;
using DotsKit.Diagnostics;
using DotsKit.Generation;
using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Solutions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DotsKit.Core.Planning;

/// <summary>
/// Builds a plan: what the template gave the solution (the base, from the current manifest), what it gives now
/// (from the next one), and git's merge of the two with the solution's own files. The plan is assembled by
/// <see cref="PlanBuilder"/> in the steps the engine's page names; this class only feeds it the services and inputs.
/// </summary>
internal interface IPlanner
{
    Task<Plan> BuildAsync(string root, Manifest? current, Manifest next, MergeMode mode, CancellationToken ct, PartStep? step = null, bool readPlan = false);
}

/// <param name="factory">Creates a fresh <see cref="PlanBuilder"/> for each planning run.</param>
/// <param name="terminal">The console the phases of the plan are reported to when DOTSKIT_PHASES is set; the rest of the time they are not measured.</param>
/// <param name="report">Takes the measured phases as one line; null writes them to the terminal's stderr. A test reads the line here.</param>
/// <param name="logger">Structured diagnostic logger for phase start/completion events.</param>
internal sealed class Planner(IPlanBuilderFactory factory, ITerminal terminal, Action<string>? report = null, ILogger<Planner>? logger = null) : IPlanner
{
    private static bool Phases => Environment.GetEnvironmentVariable("DOTSKIT_PHASES") is not null;
    private readonly ILogger<Planner> logger = logger ?? NullLogger<Planner>.Instance;

    /// <summary>Direct constructor for unit tests wiring individual fakes without a DI container.</summary>
    public Planner(IStaging staging, IRenames renames, IIgnoredFiles ignored, IReferenceRepair repair,
        IIgnoreRules rules, IStyleFormat style, IGitPatterns patterns, ITerminal terminal, Action<string>? report = null,
        IPlanStore? planStore = null, IProtectedRegistryLoader? registryLoader = null, IRunWorkspace? workspace = null)
        : this(new PlanBuilderFactory(new PlannerServices(
            staging, renames, ignored, repair, rules, style, patterns,
            planStore ?? new FileSystemPlanStore(),
            registryLoader ?? new FileSystemProtectedRegistryLoader(),
            workspace)), terminal, report)
    {
    }

    /// <param name="root">The solution's root, or the folder a new solution is made in.</param>
    /// <param name="current">The solution's manifest; null when there is no solution yet, and the base is empty.</param>
    /// <param name="next">The manifest the solution will have.</param>
    /// <param name="mode">How git merges: whether a conflict takes the template's side, and how a conflict is marked.</param>
    /// <param name="ct">Cancels the plan.</param>
    /// <param name="step">
    /// A step of an upgrade a part at a time: the base takes the next output of the parts merged before, the target
    /// that and this part; null for the whole upgrade.
    /// </param>
    /// <param name="readPlan">
    /// Whether the plan file of an upgrade in progress is the plan of this run. A run that starts an upgrade derives its
    /// own; a file of an upgrade that is over, or one a <c>git reset --hard</c> rolled back, is not read.
    /// </param>
    public async Task<Plan> BuildAsync(string root, Manifest? current, Manifest next, MergeMode mode, CancellationToken ct, PartStep? step = null, bool readPlan = false)
    {
        var builder = factory.Create(new PlanRequest(root, current, next, mode, step, readPlan), ct);
        var phases = new List<(string Name, long Ms)>();
        var trackTiming = Phases || logger.IsEnabled(LogLevel.Information);
        async Task Step(string name, Func<Task> run)
        {
            logger.PlanPhaseStarted(name);
            if (!trackTiming)
            {
                await run();
                return;
            }

            var watch = Stopwatch.StartNew();
            await run();
            watch.Stop();
            phases.Add((name, watch.ElapsedMilliseconds));
            logger.PlanPhaseCompleted(name, watch.ElapsedMilliseconds);
        }

        await Step("From", builder.From);
        await Step("To", builder.To);
        await Step("WithRegistry", builder.WithRegistry);
        // Split derives the nodes and their order together: the reference graph is what orders them (ADR-010), so a
        // step of its own would have nothing left to name.
        await Step("Split", builder.Split);
        await Step("Covered", builder.Covered);
        Plan? plan = null;
        await Step("Build", async () => plan = await builder.Build());
        if (Phases)
        {
            var line = string.Join("; ", phases.Select(p => $"{p.Name} {p.Ms} ms"));
            if (report is null)
            {
                terminal.Error($"phases: {line}");
            }
            else
            {
                report(line);
            }
        }

        return plan!;
    }
}
