using DotsKit.Commands;
using DotsKit.Core.Planning;
using DotsKit.Io;

namespace DotsKit.Tests.Planning;

/// <summary>
/// The parts of a run after the first one come from the plan beside the manifest, not from the tree: a file that
/// appeared after the upgrade began, or a tree edited between parts, moves nothing (ADR-010).
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class UpgradePartsFromFileTests
{
    private const string Orders = "src/services/ST.Demo.Orders";

    /// <summary>A solution of this shape: the shared files and one service with a project.</summary>
    private static string Solution()
    {
        var root = Folders.NewTemp("parts-file");
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/main");
        Directory.CreateDirectory(Path.Combine(root, Orders, "ST.Demo.Orders.Domain"));
        File.WriteAllText(Path.Combine(root, "Directory.Packages.props"), "");
        File.WriteAllText(Path.Combine(root, Orders, "ST.Demo.Orders.Domain", "ST.Demo.Orders.Domain.csproj"), "");
        return root;
    }

    private static UpgradeInProgress UpgradeTo(string to) => new() { To = to, Done = [] };

    /// <summary>The first run has written the plan, and every later run reads its parts instead of the tree.</summary>
    [Test]
    public void APartWrittenInThePlan_IsReadBackOnALaterRun()
    {
        var root = Solution();
        IReadOnlyList<PlanNode> nodes =
        [
            new(UpgradeParts.Shared, ["Directory.Packages.props"], []),
            new("ST.Demo.Orders", [], [new("ST.Demo.Orders.Domain", [Orders + "/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.csproj"], [])]),
        ];
        StoredPlan.Of(nodes, "3.0.0").Write(root);

        var parts = UpgradeCommand.PartsOf(root, UpgradeTo("3.0.0"), Folders.RelativeFiles(root).ToList(), _ => false);

        parts.ShouldBe([UpgradeParts.Shared, "ST.Demo.Orders"]);
    }

    /// <summary>A plan of another release is no plan of this upgrade: the parts are derived again, and the file is overwritten by the run.</summary>
    [Test]
    public void APlanOfAnotherRelease_IsNotThisUpgradesPlan()
    {
        var root = Solution();
        StoredPlan.Of([new("only-in-2.9", [], [])], "2.9.2").Write(root);

        var parts = UpgradeCommand.PartsOf(root, UpgradeTo("3.0.0"), Folders.RelativeFiles(root).ToList(),
            p => p == "Directory.Packages.props");

        parts.ShouldNotContain("only-in-2.9");
        parts.ShouldContain(UpgradeParts.Shared);
    }

    /// <summary>A file that appeared after the upgrade began takes no part: the plan is the list, and a path outside it stops nothing.</summary>
    [Test]
    public void AFileThatAppearedAfterTheUpgradeBegan_TakesNoPartOfItsOwn()
    {
        var root = Solution();
        StoredPlan.Of([new(UpgradeParts.Shared, ["Directory.Packages.props"], [])], "3.0.0").Write(root);
        File.WriteAllText(Path.Combine(root, "Notes.md"), "");

        var parts = UpgradeCommand.PartsOf(root, UpgradeTo("3.0.0"), Folders.RelativeFiles(root).ToList(), _ => false);

        parts.ShouldBe([UpgradeParts.Shared]);
    }
}
