using System.Diagnostics;
using DotsKit.Generation;
using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Solutions;

namespace DotsKit.Planning;

/// <summary>
/// Builds a plan: what the template gave the solution (the base, from the current manifest), what it gives now
/// (from the next one), and git's merge of the two with the solution's own files. The plan is assembled by
/// <see cref="PlanBuilder"/> in the steps the engine's page names; this class only feeds it the services and inputs.
/// </summary>
internal interface IPlanner
{
    Task<Plan> BuildAsync(string root, Manifest? current, Manifest next, MergeMode mode, CancellationToken ct, PartStep? step = null, bool readPlan = false);
}

/// <param name="staging">Generates the template's output, the base and the target of the merge.</param>
/// <param name="renames">The files the template moved between its versions, from git's rename detection.</param>
/// <param name="ignored">The files the solution's git ignores: they are no part of the plan.</param>
/// <param name="repair">Repairs the references the merge leaves broken: the moved types and the missing projects.</param>
/// <param name="rules">The ignore rules of the solution, for the files the plan leaves alone.</param>
/// <param name="style">The format of the solution's files, for the merge to write in it.</param>
/// <param name="patterns">Matches the registry's masks, as git reads them.</param>
/// <param name="terminal">The console the phases of the plan are reported to when DOTSKIT_PHASES is set; the rest of the time they are not measured.</param>
/// <param name="report">Takes the measured phases as one line; null writes them to the terminal's stderr. A test reads the line here.</param>
/// <param name="planStore">Reads stored plans for an upgrade in progress; defaults to the file system store.</param>
/// <param name="registryLoader">Loads the protected-files registry; defaults to the file system loader.</param>
/// <param name="workspace">Optional scoped workspace for temporary overlay trees.</param>
internal sealed class Planner(IStaging staging, IRenames renames, IIgnoredFiles ignored, IReferenceRepair repair,
    IIgnoreRules rules, IStyleFormat style, IGitPatterns patterns, ITerminal terminal, Action<string>? report = null,
    IPlanStore? planStore = null, IProtectedRegistryLoader? registryLoader = null, IRunWorkspace? workspace = null) : IPlanner
{
    private static readonly bool Phases = Environment.GetEnvironmentVariable("DOTSKIT_PHASES") is not null;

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
        var builder = new PlanBuilder(staging, renames, ignored, repair, rules, style, patterns, root, current, next, mode, step, ct, readPlan, planStore, registryLoader, workspace);
        var phases = new List<(string Name, long Ms)>();
        async Task Step(string name, Func<Task> run)
        {
            if (!Phases)
            {
                await run();
                return;
            }

            var watch = Stopwatch.StartNew();
            await run();
            phases.Add((name, watch.ElapsedMilliseconds));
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
