using DotsKit.Commands;
using DotsKit.Io;
using DotsKit.Core.Planning;
using Microsoft.Extensions.DependencyInjection;

namespace DotsKit.Tests.Infrastructure;

/// <summary>
/// Verifies <see cref="CliTestExecutionContext"/> DI scope validation, workspace isolation,
/// externally-owned instance lifetimes, and factory deduplication.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class CliTestExecutionContextTests
{
    private sealed class DummyPlanStore : IPlanStore
    {
        public StoredPlan? Load(string root) => null;

        public void Save(string root, StoredPlan plan) { }

        public void Remove(string root) { }
    }

    [Test]
    public async Task DiContainer_ResolvesAllCommandsAndServices_WithStrictScopeValidation()
    {
        await using var ctx = new CliTestExecutionContext();

        ctx.Assert(sp =>
        {
            sp.GetRequiredService<NewCommand>().ShouldNotBeNull();
            sp.GetRequiredService<UpgradeCommand>().ShouldNotBeNull();
            sp.GetRequiredService<InitCommand>().ShouldNotBeNull();
            sp.GetRequiredService<IUpgradeSaga>().ShouldNotBeNull();
            sp.GetRequiredService<IPlanStore>().ShouldNotBeNull();
            sp.GetRequiredService<IManifestStore>().ShouldNotBeNull();
            sp.GetRequiredService<IProtectedRegistryLoader>().ShouldNotBeNull();
            sp.GetRequiredService<IUpgradeReportWriter>().ShouldNotBeNull();
            sp.GetRequiredService<ISdkChecker>().ShouldNotBeNull();
            sp.GetRequiredService<IPlanner>().ShouldNotBeNull();
            sp.GetRequiredService<IPlanWriter>().ShouldNotBeNull();
            sp.GetRequiredService<IPlanExecution>().ShouldNotBeNull();
            sp.GetRequiredService<IPlanReport>().ShouldNotBeNull();
            sp.GetRequiredService<IPlanBuilderFactory>().ShouldNotBeNull();
            sp.GetRequiredService<IRandom>().ShouldNotBeNull();
            sp.GetRequiredService<TimeProvider>().ShouldNotBeNull();
            sp.GetRequiredService<DotsKit.Solutions.IReferenceRepair>().ShouldNotBeNull();
            sp.GetRequiredService<DotsKit.Solutions.ISolutionRootLocator>().ShouldNotBeNull();
            sp.GetRequiredService<DotsKit.Generation.IReleaseAge>().ShouldNotBeNull();
            sp.GetRequiredService<DotsKit.Generation.IPackageTrust>().ShouldNotBeNull();
        });
    }

    [Test]
    public async Task RunWorkspace_StaysAliveAcrossActAndAssertScopes_AndCleansUpOnDispose()
    {
        string workspaceDir;
        await using (var ctx = new CliTestExecutionContext())
        {
            string? markerPath = null;
            await ctx.ActAsync(sp =>
            {
                var ws = sp.GetRequiredService<IRunWorkspace>();
                var temp = ws.NewTemp("probe");
                markerPath = Path.Combine(temp, "marker.txt");
                File.WriteAllText(markerPath, "ok");
                return Task.CompletedTask;
            });

            // Resolving IRunWorkspace inside ActAsync must NOT dispose it when ActAsync's scope exits.
            ctx.Assert(sp =>
            {
                var ws = sp.GetRequiredService<IRunWorkspace>();
                Directory.Exists(ws.Root).ShouldBeTrue();
                File.Exists(markerPath).ShouldBeTrue();
            });

            workspaceDir = ctx.Workspace.Root;
            Directory.Exists(workspaceDir).ShouldBeTrue();
        }

        Directory.Exists(workspaceDir).ShouldBeFalse("disposing CliTestExecutionContext must clean up its isolated temp workspace");
    }

    [Test]
    public async Task FactoryRegistration_SharesSingleInstanceAcrossServiceAndImplementation()
    {
        await using var ctx = new CliTestExecutionContext();
        var calls = 0;
        ctx.Register<IPlanStore, DummyPlanStore>(() =>
        {
            calls++;
            return new DummyPlanStore();
        });

        await ctx.ActAsync(sp =>
        {
            var asInterface = sp.GetRequiredService<IPlanStore>();
            var asImpl = sp.GetRequiredService<DummyPlanStore>();
            ReferenceEquals(asInterface, asImpl).ShouldBeTrue();
            return Task.CompletedTask;
        });

        calls.ShouldBe(1);
    }
}
