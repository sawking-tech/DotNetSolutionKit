using DotsKit.Io;
using DotsKit.Solutions;

namespace DotsKit.Tests.Solutions;

/// <summary>
/// ADR-010: a solution file of the <c>structural-aggregator</c> class is written by <c>dotnet sln</c> from the projects
/// it lists, never merged by its lines - no merge of two GUIDs keeps them apart. The tool therefore needs the projects
/// each solution gains and loses, read from the three trees alike, so a project the template added is seen once and a
/// project of the team's own stays out.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class SolutionMembershipTests
{
    private const string Solution = "src/common/ST.Demo.Common.sln";

    private static readonly string Root = Folders.NewTemp("membership");

    private static string Project(string name) =>
        $"Project(\"{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}\") = \"{name}\", \"{name}\\{name}.csproj\", \"{{30C2C50E-CE11-4405-9593-189C878FD099}}\"\nEndProject\n";

    private static string SolutionText(params string[] names) =>
        "\nMicrosoft Visual Studio Solution File, Format Version 12.00\n" + string.Concat(names.Select(Project)) + "Global\nEndGlobal\n";

    private static string Tree(string name, params string[] projects)
    {
        var tree = Path.Combine(Root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(tree, Solution))!);
        File.WriteAllText(Path.Combine(tree, Solution), SolutionText(projects));
        foreach (var project in projects)
        {
            var file = Path.Combine(tree, Path.GetDirectoryName(Solution)!, project, project + ".csproj");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "<Project />");
        }

        return tree;
    }

    /// <summary>A project the template added appears in the solution's list; a project the team added itself stays out.</summary>
    [Test]
    public void AProjectTheTemplateAdded_IsAdded_AndTheTeamsOwnStaysOut()
    {
        var (tree, @base, next) = (Tree("root-a", "Common", "Team"), Tree("base-a", "Common"), Tree("next-a", "Common", "Contracts"));
        // The merge wrote the project's file into the tree; the solution does not list it yet.
        var file = Path.Combine(tree, Path.GetDirectoryName(Solution)!, "Contracts", "Contracts.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "<Project />");

        var change = SolutionProjects.MembershipOf(tree, @base, next, [Solution]).Solutions.Single();

        change.SolutionFile.ShouldBe(Solution);
        change.Change.Add.ShouldBe(["Contracts/Contracts.csproj"]);
        change.Change.Remove.ShouldBeEmpty("a project of the team's own is never removed");
    }

    /// <summary>A project of the target whose folder is not in the tree yet belongs to an unmerged part and waits for it.</summary>
    [Test]
    public void AProjectTheTreeDoesNotHoldYet_WaitsForItsPart()
    {
        var (tree, @base, next) = (Tree("root-d", "Common"), Tree("base-d", "Common"), Tree("next-d", "Common", "Contracts"));

        var change = SolutionProjects.MembershipOf(tree, @base, next, [Solution]).Solutions.Single().Change;

        change.Add.ShouldBe(["Contracts/Contracts.csproj"]);
    }

    /// <summary>A project the template gave up leaves the list when the solution still has it; a team's project stays.</summary>
    [Test]
    public void AProjectTheTemplateGaveUp_IsRemoved_WhenTheSolutionStillListsIt()
    {
        var (tree, @base, next) = (Tree("root-b", "Common", "Gone"), Tree("base-b", "Common", "Gone"), Tree("next-b", "Common"));

        var change = SolutionProjects.MembershipOf(tree, @base, next, [Solution]).Solutions.Single().Change;

        change.Remove.ShouldBe(["Gone/Gone.csproj"]);
        change.Add.ShouldBeEmpty();
    }

    /// <summary>Every solution of the registry gets its own entry, each read in its own folder's path space.</summary>
    [Test]
    public void EverySolutionFile_GetsItsOwnEntry()
    {
        const string all = "src/services/ST.Demo.All.sln";
        var tree = Tree("root-c", "Common");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(tree, all))!);
        File.WriteAllText(Path.Combine(tree, all), SolutionText("ST.Demo.Orders.API"));
        var api = Path.Combine(tree, "src/services", "ST.Demo.Orders.API", "ST.Demo.Orders.API.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(api)!);
        File.WriteAllText(api, "<Project />");

        var files = SolutionProjects.MembershipOf(tree, tree, tree, [all, Solution]);

        files.Solutions.Select(s => s.SolutionFile).ShouldBe([all, Solution]);
        files.Solutions.All(s => s.Change.IsEmpty).ShouldBeTrue("the three trees are the same one");
    }

    [Test]
    public void MainAllSln_ReadsGeneratedTreeProjectsDirectlyFromSrc_WithoutDotnetSlnAdd()
    {
        const string all = "src/services/ST.Demo.All.sln";
        var root = Folders.NewTemp("mem-root");
        var @base = Folders.NewTemp("mem-base");
        var next = Folders.NewTemp("mem-next");

        foreach (var dir in new[] { root, @base, next })
        {
            Directory.CreateDirectory(Path.Combine(dir, "src/services"));
            File.WriteAllText(Path.Combine(dir, all), SolutionText("ST.Demo.Orders/ST.Demo.Orders.API"));
        }

        // Base has only Orders on disk; next has Orders + newly added Billing on disk (even though next's All.sln wasn't updated by dotnet sln add).
        Directory.CreateDirectory(Path.Combine(@base, "src/services/ST.Demo.Orders/ST.Demo.Orders.API"));
        File.WriteAllText(Path.Combine(@base, "src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj"), "<Project />");

        Directory.CreateDirectory(Path.Combine(next, "src/services/ST.Demo.Orders/ST.Demo.Orders.API"));
        File.WriteAllText(Path.Combine(next, "src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj"), "<Project />");
        Directory.CreateDirectory(Path.Combine(next, "src/services/ST.Demo.Billing/ST.Demo.Billing.API"));
        File.WriteAllText(Path.Combine(next, "src/services/ST.Demo.Billing/ST.Demo.Billing.API/ST.Demo.Billing.API.csproj"), "<Project />");

        var change = SolutionProjects.MembershipOf(root, @base, next, [all]).Solutions.Single().Change;

        change.Add.ShouldBe(["ST.Demo.Billing/ST.Demo.Billing.API/ST.Demo.Billing.API.csproj"]);
        change.Remove.ShouldBeEmpty();
    }
}
