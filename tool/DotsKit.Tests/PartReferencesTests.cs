using DotsKit.Io;
using DotsKit.Planning;
using DotsKit.Solutions;

namespace DotsKit.Tests;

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

    /// <summary>A service's projects are its node's children: they take no part in the order, and their references are not read.</summary>
    [Test]
    public void AServiceProject_IsNoPartOfTheOrder()
    {
        var root = Tree(
            ("src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj",
                Project("..\\..\\..\\common\\ST.Demo.Common\\ST.Demo.Common.csproj")),
            ("src/common/ST.Demo.Common/ST.Demo.Common.csproj", Project()));
        string[] files = ["src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj",
            "src/common/ST.Demo.Common/ST.Demo.Common.csproj"];

        var references = PartReferences.Read(root, files);

        references.Keys.ShouldBe(["common/ST.Demo.Common"]);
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
}
