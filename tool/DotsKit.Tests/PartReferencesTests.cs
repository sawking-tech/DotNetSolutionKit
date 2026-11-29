using DotsKit.Io;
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
}
