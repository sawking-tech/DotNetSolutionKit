using DotsKit.Core.Planning;
using DotsKit.Io;

namespace DotsKit.Tests.Planning;

[TestFixture]
internal sealed class PlanBuilderSolutionFilesTests
{
    private string root = "";

    [SetUp]
    public void SetUp() => root = Folders.NewTemp("plan-builder-sln");

    [TearDown]
    public void TearDown() => Folders.DeleteTree(root);

    [TestCase("src/services/ST.Demo.All.sln", FileClass.StructuralAggregator, true, true)]
    [TestCase("src/services/ST.Demo.All.slnx", FileClass.StructuralAggregator, true, true)]
    [TestCase("src/services/Stock/ST.Demo.Stock.sln", FileClass.StructuralAggregator, false, false)]
    [TestCase("src/services/Orders/ST.Demo.Orders.sln", FileClass.Mergeable, true, false)]
    [TestCase("src/common/ST.Demo.Common/ST.Demo.Common.csproj", FileClass.StructuralAggregator, true, false)]
    public void ExistingSolutionFiles_selects_only_existing_structural_aggregator_solutions(
        string relativePath, FileClass fileClass, bool existsOnDisk, bool expectedIncluded)
    {
        if (existsOnDisk)
        {
            var full = Path.Combine(root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "");
        }

        var registry = new Dictionary<string, ProtectedFile>(StringComparer.Ordinal)
        {
            [relativePath] = new(relativePath, fileClass, Gate: true, AllowForce: false, Rationale: "test")
        };

        var selected = PlanBuilder.ExistingSolutionFiles(root, registry);

        selected.Contains(relativePath).ShouldBe(expectedIncluded);
    }
}
