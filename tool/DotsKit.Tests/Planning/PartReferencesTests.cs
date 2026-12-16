using DotsKit.Io;
using DotsKit.Core.Planning;
using DotsKit.Solutions;

namespace DotsKit.Tests.Planning;

/// <summary>
/// The reference graph the order of an upgrade is read from (ADR-010): each part's ProjectReference items, read from
/// every project that is a part of its own. Nothing in the reading knows a folder's name - common, framework and a
/// folder the team adds are read the same way.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class PartReferencesTests
{
    private static string Tree(params (string Path, string Text)[] files)
    {
        var root = Folders.NewTemp("references");
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }

        return root;
    }

    private static string Project(params string[] references) =>
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n"
        + string.Concat(references.Select(r => $"    <ProjectReference Include=\"{r}\" />\n"))
        + "  </ItemGroup>\n</Project>\n";

    /// <summary>
    /// A project of a module the template added reads its references as any other part does: the graph, not the
    /// folder's name, says where the part goes.
    /// </summary>
    [Test]
    public void AModuleTheTemplateAdded_IsReadLikeCommon()
    {
        var root = Tree(
            ("src/framework/ST.Demo.Framework.DomainEvents/ST.Demo.Framework.DomainEvents.csproj", Project()),
            ("src/common/ST.Demo.Common/ST.Demo.Common.csproj",
                Project("..\\..\\framework\\ST.Demo.Framework.DomainEvents\\ST.Demo.Framework.DomainEvents.csproj")));
        string[] files = ["src/framework/ST.Demo.Framework.DomainEvents/ST.Demo.Framework.DomainEvents.csproj",
            "src/common/ST.Demo.Common/ST.Demo.Common.csproj"];

        var references = PartReferences.Read(root, files);

        // The graph says the type comes from the module before it leaves Common.
        references["common/ST.Demo.Common"].ShouldBe(["framework/ST.Demo.Framework.DomainEvents"]);
        references["framework/ST.Demo.Framework.DomainEvents"].ShouldBeEmpty();
    }

    /// <summary>A service's projects are its node's children, and the references they name order the service
    /// against the others: the project's line is the same line every edge comes from.</summary>
    [Test]
    public void AServiceProject_OrdersItsServiceByItsReferences()
    {
        var root = Tree(
            ("src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj",
                Project("..\\..\\..\\common\\ST.Demo.Common\\ST.Demo.Common.csproj")),
            ("src/common/ST.Demo.Common/ST.Demo.Common.csproj", Project()));
        string[] files = ["src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj",
            "src/common/ST.Demo.Common/ST.Demo.Common.csproj"];

        var references = PartReferences.Read(root, files);

        references.Keys.Order(StringComparer.Ordinal).ShouldBe(["ST.Demo.Orders", "common/ST.Demo.Common"]);
        references["ST.Demo.Orders"].ShouldContain("common/ST.Demo.Common");
    }

    /// <summary>
    /// The upgrade that moves types from Common down to a module the template added, as 3.0 does: the module's
    /// projects reference Common's (the graph), and the moved types leave Common's projects for the module's (the
    /// moves). The two orders contradict each other, and the graph's stands: no cycle, Common's part first.
    /// </summary>
    [Test]
    public void AMoveTheGraphOrdersTheOtherWay_AddsNoEdge_AndThePlanHasNoCycle()
    {
        var root = Tree(
            ("src/common/ST.Demo.Common.Application/ST.Demo.Common.Application.csproj", Project()),
            ("src/common/ST.Demo.Common.Infrastructure/ST.Demo.Common.Infrastructure.csproj",
                Project("..\\ST.Demo.Common.Application\\ST.Demo.Common.Application.csproj")),
            ("src/framework/ST.Demo.Framework.Audit/ST.Demo.Framework.Audit.csproj",
                Project("..\\..\\common\\ST.Demo.Common.Application\\ST.Demo.Common.Application.csproj",
                    "..\\..\\common\\ST.Demo.Common.Infrastructure\\ST.Demo.Common.Infrastructure.csproj")),
            ("src/framework/ST.Demo.Framework.Audit.Tests/ST.Demo.Framework.Audit.Tests.csproj",
                Project("..\\ST.Demo.Framework.Audit\\ST.Demo.Framework.Audit.csproj")));
        string[] files = ["src/common/ST.Demo.Common.Application/ST.Demo.Common.Application.csproj",
            "src/common/ST.Demo.Common.Infrastructure/ST.Demo.Common.Infrastructure.csproj",
            "src/framework/ST.Demo.Framework.Audit/ST.Demo.Framework.Audit.csproj",
            "src/framework/ST.Demo.Framework.Audit.Tests/ST.Demo.Framework.Audit.Tests.csproj"];
        // The audit types leave Common.Infrastructure for Framework.Audit, as the stand's upgrade to 3.0 moves them.
        (string From, string To)[] moves = [("common/ST.Demo.Common.Infrastructure", "framework/ST.Demo.Framework.Audit")];

        var references = PartReferences.WithMoves(PartReferences.Read(root, files), moves);
        var parts = UpgradeParts.In(files, references: references);

        parts.ShouldBe(["shared", "common/ST.Demo.Common.Application", "common/ST.Demo.Common.Infrastructure",
            "framework/ST.Demo.Framework.Audit", "framework/ST.Demo.Framework.Audit.Tests"]);
    }

    /// <summary>A move between parts the graph leaves unordered still orders them: the type arrives before it leaves.</summary>
    [Test]
    public void AMoveTheGraphIsSilentOn_OrdersTheDestinationFirst()
    {
        var root = Tree(
            ("src/common/ST.Demo.Common/ST.Demo.Common.csproj", Project()),
            ("src/framework/ST.Demo.Framework.DomainEvents/ST.Demo.Framework.DomainEvents.csproj", Project()));
        string[] files = ["src/common/ST.Demo.Common/ST.Demo.Common.csproj",
            "src/framework/ST.Demo.Framework.DomainEvents/ST.Demo.Framework.DomainEvents.csproj"];
        (string From, string To)[] moves = [("common/ST.Demo.Common", "framework/ST.Demo.Framework.DomainEvents")];

        var references = PartReferences.WithMoves(PartReferences.Read(root, files), moves);
        var parts = UpgradeParts.In(files, references: references);

        parts.ShouldBe(["shared", "framework/ST.Demo.Framework.DomainEvents", "common/ST.Demo.Common"]);
    }

    /// <summary>
    /// A service whose project references another service's project orders its service after that one: the edge
    /// comes from the same ProjectReference line every edge comes from, and the alphabetical order of the services
    /// says nothing of who uses whom - the names here run against the graph, so a name order would fail.
    /// </summary>
    [Test]
    public void AServiceReferencingAnotherService_OrdersTheUsedOneFirst()
    {
        const string billing = "src/services/ST.Demo.Auth/ST.Demo.Auth.Infrastructure/ST.Demo.Auth.Infrastructure.csproj";
        const string auth = "src/services/ST.Demo.Billing/ST.Demo.Billing.Infrastructure/ST.Demo.Billing.Infrastructure.csproj";
        var files = new List<string> { billing, auth }
            .Concat(["src/common/ST.Demo.Common/ST.Demo.Common.csproj", "src/common/ST.Demo.Common/Entity.cs"])
            .ToList();
        var root = Tree(
            (billing, Project(@"../../ST.Demo.Billing/ST.Demo.Billing.Infrastructure/ST.Demo.Billing.Infrastructure.csproj")),
            (auth, Project()),
            ("src/common/ST.Demo.Common/ST.Demo.Common.csproj", Project()));

        var references = PartReferences.Read(root, files);
        var parts = UpgradeParts.In(files, references: references);

        // ST.Demo.Auth uses ST.Demo.Billing: the used one first, against the alphabet (Auth < Billing by name).
        references["ST.Demo.Auth"].ShouldContain("ST.Demo.Billing");
        parts.ToList().IndexOf("ST.Demo.Billing").ShouldBeLessThan(parts.ToList().IndexOf("ST.Demo.Auth"));
    }

    [Test]
    public void ANodeChildren_OrderedByTheProjectsGraph_TheUsedProjectBeforeItsUser()
    {
        const string infra = "src/services/ST.Demo.Orders/ST.Demo.Orders.Infrastructure/ST.Demo.Orders.Infrastructure.csproj";
        const string api = "src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj";
        var paths = new List<string>
        {
            infra, api,
            "src/services/ST.Demo.Orders/ST.Demo.Orders.API/Program.cs",
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Infrastructure/Repo.cs",
        };
        var graph = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            [api[..api.LastIndexOf('/')]] = new HashSet<string>([infra[..infra.LastIndexOf('/')]]),
            [infra[..infra.LastIndexOf('/')]] = new HashSet<string>(StringComparer.Ordinal),
        };

        var node = UpgradeParts.Nodes(paths, projectGraph: graph).Single(n => n.Name == "ST.Demo.Orders");

        node.Children.Select(c => c.Name).ShouldBe(["ST.Demo.Orders.Infrastructure", "ST.Demo.Orders.API"], ignoreOrder: false);
    }

    [Test]
    public void Projects_RootLevelCsproj_DoesNotThrowArgumentOutOfRange()
    {
        var root = Io.Folders.NewTemp("adv-root-csproj");
        File.WriteAllText(Path.Combine(root, "RootApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        var graph = PartReferences.Projects(root, ["RootApp.csproj"]);
        graph.Count.ShouldBe(1);
    }

    [Test]
    public void Projects_TwoProjectsInSameFolder_GroupsWithoutDuplicateKey()
    {
        var root = Io.Folders.NewTemp("adv-two-csproj");
        var folder = Path.Combine(root, "src", "common", "Shared");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "A.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(folder, "B.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        var graph = PartReferences.Projects(root, ["src/common/Shared/A.csproj", "src/common/Shared/B.csproj"]);
        graph.ContainsKey("src/common/Shared").ShouldBeTrue();
    }
}
