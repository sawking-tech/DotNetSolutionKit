using DotsKit.Core.Planning;

namespace DotsKit.Tests.Planning;

/// <summary>
/// The node's compensation is the strictest of the strategies of the registry files it holds (ADR-010): a repair
/// outweighs a stub, and a node of no registry file is ordinary - null - where the build decides.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class NodeCompensationTests
{
    private static ProtectedFile Entry(FileClass @class) => new("pattern", @class, Gate: false, AllowForce: false, "why");

    [Test]
    public void ANodeOfNoRegistryFile_IsOrdinary() =>
        FileStrategy.OfNode([]).ShouldBeNull();

    [Test]
    public void ARepairOutweighsAStub() =>
        FileStrategy.OfNode([Entry(FileClass.Cascading), Entry(FileClass.Composable)]).ShouldBe(Compensation.Exact);

    [Test]
    public void ANodeOfStubsAlone_KeepsTheStub() =>
        FileStrategy.OfNode([Entry(FileClass.Cascading), Entry(FileClass.Mergeable)]).ShouldBe(Compensation.None);

    [Test]
    public void AnAtomicFileMakesTheNodeNever_UnlessARepairStandsBeside()
    {
        FileStrategy.OfNode([Entry(FileClass.Atomic)]).ShouldBe(Compensation.Never);
        FileStrategy.OfNode([Entry(FileClass.Atomic), Entry(FileClass.StructuralAggregator)]).ShouldBe(Compensation.Exact);
    }
}
