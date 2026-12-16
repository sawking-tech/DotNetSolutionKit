using DotsKit.Core.Planning;
using DotsKit.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace DotsKit.Tests.Planning;

/// <summary>
/// Isolated in-memory tests for <see cref="UpgradeSaga"/> state transitions, crash recovery,
/// and stale-plan replacement after <c>git reset --hard</c>.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class UpgradeSagaTests
{
    private sealed class InMemoryPlanStore : IPlanStore
    {
        public Dictionary<string, StoredPlan> Plans { get; } = new(StringComparer.Ordinal);

        public StoredPlan? Load(string root) => Plans.GetValueOrDefault(root);

        public void Save(string root, StoredPlan plan) => Plans[root] = plan;

        public void Remove(string root) => Plans.Remove(root);
    }

    private sealed class InMemoryManifestStore : IManifestStore
    {
        public Dictionary<string, Manifest> Manifests { get; } = new(StringComparer.Ordinal);

        public Manifest? Load(string root) => Manifests.GetValueOrDefault(root);

        public void Save(string root, Manifest manifest) => Manifests[root] = manifest;
    }

    [Test]
    public async Task FullLifecycle_TransitionsCleanlyThroughConflictGatePauseAndFinish()
    {
        await using var ctx = new CliTestExecutionContext();
        var planStore = new InMemoryPlanStore();
        var manifestStore = new InMemoryManifestStore();
        ctx.Register<IPlanStore, InMemoryPlanStore>(planStore);
        ctx.Register<IManifestStore, InMemoryManifestStore>(manifestStore);

        const string root = "virtual:/solution";
        var initialPlan = StoredPlan.Of(
        [
            new PlanNode(UpgradeParts.Shared, ["src/Directory.Packages.props"], []) { Gate = true },
            new PlanNode("Orders", ["src/services/Orders/Program.cs"], []) { Gate = true },
        ], "4.0.0");

        await ctx.ActAsync(sp =>
        {
            var saga = sp.GetRequiredService<IUpgradeSaga>();
            saga.EnsurePlanSaved(root, initialPlan);

            var upgrade = new UpgradeInProgress { To = "4.0.0", Done = [] };
            saga.EnterNode(root, UpgradeParts.Shared, upgrade);
            saga.IsMergeStanding(root).ShouldBeFalse();
            saga.MarkAdapted(root);
            saga.IsMergeStanding(root).ShouldBeTrue();
            saga.BeginCheck(root);
            saga.MarkCommitted(root, UpgradeParts.Shared);

            var afterShared = new UpgradeInProgress { To = "4.0.0", Done = [UpgradeParts.Shared] };
            saga.EnterNode(root, "Orders", afterShared);
            saga.MarkConflicted(root, "Orders");

            saga.EnterNode(root, "Orders", afterShared);
            saga.IsMergeStanding(root).ShouldBeTrue();
            saga.BeginCheck(root);
            saga.MarkAdvising(root);

            var current = new Manifest { Template = "3.0.0", Solution = ["-N", "ST", "-P", "Demo"], Services = [["-S", "Orders"]] };
            saga.PauseOnGate(root, current, afterShared, "Orders", [UpgradeParts.Shared, "Orders"]);
            return Task.CompletedTask;
        });

        ctx.Assert(sp =>
        {
            var saga = sp.GetRequiredService<IUpgradeSaga>();
            var stored = saga.LoadPlan(root)!;
            stored.State.ShouldBe(RunState.PausedOnGate);
            stored.Node.ShouldBe("Orders");
            manifestStore.Load(root)!.Upgrade!.PausedOnGate.ShouldBe("Orders");

            saga.EnterResumeCheck(root, "Orders");
            saga.PauseAfterFailedResume(root);
            saga.LoadPlan(root)!.State.ShouldBe(RunState.PausedOnGate);

            saga.EnterResumeCheck(root, "Orders");
            saga.MarkCommitted(root, "Orders");
            saga.RemovePlan(root);
            saga.LoadPlan(root).ShouldBeNull();
        });
    }

    [Test]
    public async Task EnterNode_RecoversWhenProcessDiedInCheckingAfterManifestMarkedNodeDone()
    {
        await using var ctx = new CliTestExecutionContext();
        var planStore = new InMemoryPlanStore();
        ctx.Register<IPlanStore, InMemoryPlanStore>(planStore);
        ctx.Register<IManifestStore, InMemoryManifestStore>(new InMemoryManifestStore());

        const string root = "virtual:/crash-recovery";
        var crashed = StoredPlan.Of([new PlanNode(UpgradeParts.Shared, ["a"], []), new PlanNode("Orders", ["b"], [])], "4.0.0")
            .At(RunState.Checking, UpgradeParts.Shared);
        planStore.Save(root, crashed);

        await ctx.ActAsync(sp =>
        {
            var saga = sp.GetRequiredService<IUpgradeSaga>();
            saga.EnterNode(root, "Orders", new UpgradeInProgress { To = "4.0.0", Done = [UpgradeParts.Shared] });
            return Task.CompletedTask;
        });

        ctx.Assert(_ =>
        {
            var recovered = planStore.Load(root)!;
            recovered.State.ShouldBe(RunState.Merging);
            recovered.Node.ShouldBe("Orders");
        });
    }

    [TestCase(RunState.PausedOnGate)]
    [TestCase(RunState.Conflicted)]
    public async Task EnsurePlanSaved_FreshUpgrade_OverwritesStalePlanLeftByGitReset(RunState staleState)
    {
        await using var ctx = new CliTestExecutionContext();
        var planStore = new InMemoryPlanStore();
        ctx.Register<IPlanStore, InMemoryPlanStore>(planStore);
        ctx.Register<IManifestStore, InMemoryManifestStore>(new InMemoryManifestStore());

        const string root = "virtual:/stale-reset";
        var stale = StoredPlan.Of([new PlanNode(UpgradeParts.Shared, ["a"], []) { Gate = true }], "4.0.0")
            .At(staleState, UpgradeParts.Shared);
        planStore.Save(root, stale);

        var fresh = StoredPlan.Of([new PlanNode(UpgradeParts.Shared, ["a"], []) { Gate = true }], "4.0.0");

        await ctx.ActAsync(sp =>
        {
            var saga = sp.GetRequiredService<IUpgradeSaga>();
            saga.EnsurePlanSaved(root, fresh, overwrite: true);
            saga.EnterNode(root, UpgradeParts.Shared, new UpgradeInProgress { To = "4.0.0", Done = [] });
            return Task.CompletedTask;
        });

        ctx.Assert(_ =>
        {
            var current = planStore.Load(root)!;
            current.State.ShouldBe(RunState.Merging);
            current.Node.ShouldBe(UpgradeParts.Shared);
        });
    }
}
