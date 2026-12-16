using DotsKit.Core.Planning;

namespace DotsKit.Tests.Planning;

/// <summary>
/// gate in the registry decides the check after a node (ADR-010): a node holding a file the registry gates ends with a
/// check that must pass, and a node whose files carry no gate is merged and committed without one.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class GateTests
{
    private const string Orders = "src/services/ST.Demo.Orders";

    /// <summary>The node of a service is named by its folder, the last segment of the path.</summary>
    private const string OrdersNode = "ST.Demo.Orders";

    private static readonly string[] Paths =
    [
        "Directory.Packages.props",
        $"{Orders}/{Orders}.Domain/{Orders}.Domain.csproj",
        $"{Orders}/{Orders}.Domain/Order.cs",
    ];

    /// <summary>A node whose files the registry gates is checked; a gate on any file of the node, a child's among them, is the node's.</summary>
    [Test]
    public void ANodeWithAGatedFile_IsChecked()
    {
        var nodes = UpgradeParts.Nodes(Paths, gateOn: p => p == "Directory.Packages.props");

        nodes.Single(n => n.Name == UpgradeParts.Shared).Gate.ShouldBeTrue();
        nodes.Single(n => n.Name == OrdersNode).Gate.ShouldBeFalse();
    }

    /// <summary>A gate on a file a child holds is the node's: a service is checked when a project below it carries the registry's gate.</summary>
    [Test]
    public void AGateOnAChildsFile_IsTheNodes()
    {
        var nodes = UpgradeParts.Nodes(Paths, gateOn: p => p == $"{Orders}/{Orders}.Domain/{Orders}.Domain.csproj");

        nodes.Single(n => n.Name == OrdersNode).Gate.ShouldBeTrue();
    }

    /// <summary>No registry, no gate: every node is checked, so an upgrade never walks on unbuilt code by accident.</summary>
    [Test]
    public void WithoutARegistry_EveryNodeIsChecked() =>
        UpgradeParts.Nodes(Paths).ShouldAllBe(n => n.Gate);

    /// <summary>
    /// ADR-010: a node closes with one adaptation, one build and one commit. The node that finishes the upgrade is
    /// checked whatever its files say, so a break is named while the upgrade is still in the person's hands, not
    /// after every part is behind. --no-build stays the way out when a person wants the speed.
    /// </summary>
    [TestCase(1, true, "the last node is checked though no file of it carries a gate")]
    [TestCase(0, false, "a node before the last is not checked when no file of it carries a gate")]
    public void TheNodeThatFinishesTheUpgrade_IsChecked(int at, bool gated, string why) =>
        Plan.GatedOfNodeAt(at, [false, false]).ShouldBe(gated, why);

    /// <summary>
    /// A registry that named nothing has said nothing about the tree, so the derivation of the nodes is not called at
    /// all: the builder rides the whole upgrade as one node, checked at the end - the same ride --all-at-once takes,
    /// without the flag. The one node holds every path, those the structure would not place among them.
    /// </summary>
    [Test]
    public void ARegistryThatSaysNothing_IsOneNodeOfTheWholeTree_Checked()
    {
        // Directory.Build.props is no project of a module: with a strict registry it would stop the derivation.
        var paths = new[]
        {
            "Directory.Build.props",
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs",
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.csproj",
        };

        var one = new PlanNode(UpgradeParts.Shared, [.. paths.Order(StringComparer.Ordinal)], []) { Gate = true };

        one.Paths.ShouldBe(paths.Order(StringComparer.Ordinal));
        one.Gate.ShouldBeTrue("the one node is checked, as the whole-upgrade plan always is");
        one.Children.ShouldBeEmpty("a single node has no children to order");
    }
}
