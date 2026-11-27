using DotsKit.Io;
using DotsKit.Planning;

namespace DotsKit.Tests;

/// <summary>An upgrade a part at a time: which part a path is in, which part a run takes, the trees of a step, the manifest between parts.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class UpgradeByPartTests
{
    private const string Orders = "ST.Demo.Orders";
    private const string Billing = "ST.Demo.Billing";

    [Test]
    public void APath_IsInItsServiceFolder_OrInTheSharedPart()
    {
        var map = PartMap.Of([$"src/services/{Orders}/{Orders}.API/{Orders}.API.csproj", "src/common/ST.Demo.Common/ST.Demo.Common.csproj",
            "src/capabilities/ST.Demo.Capabilities.Persistence.Mongo/ST.Demo.Capabilities.Persistence.Mongo.csproj"]);

        map.PartOf($"src/services/{Orders}/{Orders}.API/Setup/ApplicationSetup.cs").ShouldBe(Orders);
        map.PartOf("src/common/ST.Demo.Common/Domain/Entity.cs").ShouldBe("common/ST.Demo.Common");
        map.PartOf("src/common/Directory.Build.props").ShouldBe(UpgradeParts.Common);
        map.PartOf("src/capabilities/ST.Demo.Capabilities.Persistence.Mongo/MongoSetup.cs").ShouldBe(UpgradeParts.Capabilities);
        map.PartOf("src/Directory.Packages.props").ShouldBe(UpgradeParts.Shared);
        map.PartOf("src/services/ST.Demo.All.sln").ShouldBe(UpgradeParts.Shared);
        map.PartOf("deploy/compose/compose.yml").ShouldBe(UpgradeParts.Shared);
        map.OrderablePartOf("src/common/ST.Demo.Common.Infrastructure/ST.Demo.Common.Infrastructure.csproj").ShouldBe("common/ST.Demo.Common.Infrastructure");
        map.OrderablePartOf("src/capabilities/ST.Demo.Capabilities.Analytics.ClickHouse/ST.Demo.Capabilities.Analytics.ClickHouse.csproj").ShouldBe(UpgradeParts.Capabilities);
        map.OrderablePartOf($"src/services/{Orders}/{Orders}.API/{Orders}.API.csproj").ShouldBeNull();
        map.OrderablePartOf("Directory.Build.props").ShouldBeNull();
    }

    /// <summary>
    /// ADR-010: a project is a folder that holds a .csproj, wherever it sits - a project of the team's outside the
    /// template's folders is a part of its own, named by the project, and a folder with no project in it is no part.
    /// </summary>
    [Test]
    public void AProject_IsAFolderWithAProjectFile_WhereverItSits()
    {
        string[] paths = ["tools/ST.Demo.Migrator/ST.Demo.Migrator.csproj", "tools/ST.Demo.Migrator/Program.cs", "tools/notes.md"];

        UpgradeParts.In(paths).ShouldBe([UpgradeParts.Shared, "ST.Demo.Migrator"]);
        var node = UpgradeParts.Nodes(paths).Single(n => n.Name == "ST.Demo.Migrator");
        node.Children.ShouldBeEmpty("a part that is one project is the project itself");
        node.Paths.ShouldBe(["tools/ST.Demo.Migrator/Program.cs", "tools/ST.Demo.Migrator/ST.Demo.Migrator.csproj"]);
    }

    /// <summary>The five projects of a service are the children of the service's node (ADR-010): they merge with it, and the node closes as one.</summary>
    [Test]
    public void AService_IsANodeWhoseProjectsAreItsChildren()
    {
        string[] layers = ["Domain", "Application", "Infrastructure", "API", "Tests"];
        var paths = layers.Select(l => $"src/services/{Orders}/{Orders}.{l}/{Orders}.{l}.csproj")
            .Concat([$"src/services/{Orders}/{Orders}.API/Program.cs", $"src/services/{Orders}/readme.md"]).ToList();

        var node = UpgradeParts.Nodes(paths).Single(n => n.Name == Orders);

        node.Children.Select(c => c.Name).ShouldBe(layers.Select(l => $"{Orders}.{l}").Order(StringComparer.Ordinal));
        node.Paths.ShouldBe([$"src/services/{Orders}/readme.md"], "a file no project holds stays the node's own");
        node.Children.Single(c => c.Name == $"{Orders}.API").Paths.ShouldContain($"src/services/{Orders}/{Orders}.API/Program.cs");
    }

    /// <summary>A cycle of parts that reference each other stops the plan, named, before anything is merged (ADR-010).</summary>
    [Test]
    public void PartsThatReferenceEachOtherInACycle_StopThePlan_Named()
    {
        string[] paths = ["src/common/ST.Demo.Common.Domain/ST.Demo.Common.Domain.csproj", "src/common/ST.Demo.Common.Domain/d.cs",
            "src/common/ST.Demo.Common.Web/ST.Demo.Common.Web.csproj", "src/common/ST.Demo.Common.Web/w.cs"];
        var references = new Dictionary<string, IReadOnlySet<string>>
        {
            ["common/ST.Demo.Common.Domain"] = new HashSet<string> { "common/ST.Demo.Common.Web" },
            ["common/ST.Demo.Common.Web"] = new HashSet<string> { "common/ST.Demo.Common.Domain" },
        };

        var why = Should.Throw<InvalidOperationException>(() => UpgradeParts.In(paths, references: references));
        why.Message.ShouldContain("cycle");
        why.Message.ShouldContain("common/ST.Demo.Common.Domain");
        why.Message.ShouldContain("common/ST.Demo.Common.Web");
    }

    [Test]
    public void TheParts_AreTheSharedOneFirst_ThenTheServiceFoldersInOrder()
    {
        UpgradeParts.In([$"src/services/{Orders}/{Orders}.API/{Orders}.API.csproj", $"src/services/{Orders}/a.cs", "Directory.Build.props",
                $"src/services/{Billing}/{Billing}.API/{Billing}.API.csproj", $"src/services/{Billing}/b.cs", "src/common/ST.Demo.Common.Web/ST.Demo.Common.Web.csproj",
                "src/common/ST.Demo.Common.Web/w.cs", "src/common/ST.Demo.Common/ST.Demo.Common.csproj", "src/common/ST.Demo.Common/c.cs",
                "src/capabilities/ST.Demo.Capabilities.Persistence.Mongo/ST.Demo.Capabilities.Persistence.Mongo.csproj",
                "src/capabilities/ST.Demo.Capabilities.Persistence.Mongo/m.cs"])
            .ShouldBe([UpgradeParts.Shared, UpgradeParts.Capabilities, "common/ST.Demo.Common", "common/ST.Demo.Common.Web", Billing, Orders]);
    }

    /// <summary>Where the reference graph leaves two projects unordered, the order is by name - stable, so two runs on the same inputs give the same plan (ADR-010).</summary>
    [Test]
    public void TheProjectsOfCommon_ThatReferenceNoOther_GoByName()
    {
        string[] layers = ["Tests", "Web", "Infrastructure", "Application", "Contracts"];
        string[] paths = ["src/common/ST.Demo.Common.Tests/t.cs", "src/common/ST.Demo.Common.Web/w.cs", "src/common/ST.Demo.Common.Infrastructure/i.cs",
            "src/common/ST.Demo.Common.Application/a.cs", "src/common/ST.Demo.Common.Contracts/c.cs", "src/common/ST.Demo.Common/d.cs",
            .. layers.Select(l => $"src/common/ST.Demo.Common.{l}/ST.Demo.Common.{l}.csproj"),
            "src/common/ST.Demo.Common/ST.Demo.Common.csproj"];

        UpgradeParts.In(paths).ShouldBe([UpgradeParts.Shared, "common/ST.Demo.Common", "common/ST.Demo.Common.Application", "common/ST.Demo.Common.Contracts",
            "common/ST.Demo.Common.Infrastructure", "common/ST.Demo.Common.Tests", "common/ST.Demo.Common.Web"]);
    }

    [Test]
    public void TheProjectsOfCommon_GoBeforeThoseThatReferenceThem()
    {
        string[] paths = ["src/common/Directory.Build.props", "src/common/ST.Demo.Common.Application/ST.Demo.Common.Application.csproj",
            "src/common/ST.Demo.Common.Application/a.cs", "src/common/ST.Demo.Common.Web/ST.Demo.Common.Web.csproj", "src/common/ST.Demo.Common.Web/w.cs",
            "src/common/ST.Demo.Common.Domain/ST.Demo.Common.Domain.csproj", "src/common/ST.Demo.Common.Domain/d.cs"];
        var references = new Dictionary<string, IReadOnlySet<string>>
        {
            ["common/ST.Demo.Common.Application"] = new HashSet<string> { "common/ST.Demo.Common.Web" },
            ["common/ST.Demo.Common.Web"] = new HashSet<string> { "common/ST.Demo.Common.Domain" },
        };

        UpgradeParts.In(paths, references: references).ShouldBe([UpgradeParts.Shared, UpgradeParts.Common, "common/ST.Demo.Common.Domain", "common/ST.Demo.Common.Web",
            "common/ST.Demo.Common.Application"]);
    }

    /// <summary>A capability references the projects of Common, so the graph puts it after them; with no reference the order is by name.</summary>
    [Test]
    public void TheCapabilities_GoAfterTheProjectsOfCommonTheyReference()
    {
        string[] paths = ["src/common/ST.Demo.Common.Infrastructure/ST.Demo.Common.Infrastructure.csproj", "src/common/ST.Demo.Common.Infrastructure/i.cs",
            "src/capabilities/ST.Demo.Capabilities.Analytics.ClickHouse/ST.Demo.Capabilities.Analytics.ClickHouse.csproj",
            "src/capabilities/ST.Demo.Capabilities.Analytics.ClickHouse/c.cs", "src/common/ST.Demo.Common.Web/ST.Demo.Common.Web.csproj", "src/common/ST.Demo.Common.Web/w.cs"];
        var references = new Dictionary<string, IReadOnlySet<string>>
        {
            [UpgradeParts.Capabilities] = new HashSet<string> { "common/ST.Demo.Common.Infrastructure", "common/ST.Demo.Common.Web" },
        };

        UpgradeParts.In(paths, references: references).ShouldBe([UpgradeParts.Shared, "common/ST.Demo.Common.Infrastructure", "common/ST.Demo.Common.Web", UpgradeParts.Capabilities]);
        UpgradeParts.In(paths).ShouldBe([UpgradeParts.Shared, UpgradeParts.Capabilities, "common/ST.Demo.Common.Infrastructure", "common/ST.Demo.Common.Web"],
            "no reference read - the order is by name");
    }

    [Test]
    public void TheCapabilities_GoBeforeTheProjectOfCommonATypeLeavesToThem()
    {
        string[] paths = ["src/common/ST.Demo.Common.Infrastructure/ST.Demo.Common.Infrastructure.csproj", "src/common/ST.Demo.Common.Infrastructure/i.cs",
            "src/capabilities/ST.Demo.Capabilities.Analytics.ClickHouse/ST.Demo.Capabilities.Analytics.ClickHouse.csproj",
            "src/capabilities/ST.Demo.Capabilities.Analytics.ClickHouse/c.cs", "src/common/ST.Demo.Common.Web/ST.Demo.Common.Web.csproj", "src/common/ST.Demo.Common.Web/w.cs"];
        var references = new Dictionary<string, IReadOnlySet<string>>
        {
            ["common/ST.Demo.Common.Infrastructure"] = new HashSet<string> { UpgradeParts.Capabilities },
        };

        UpgradeParts.In(paths, references: references).ShouldBe([UpgradeParts.Shared, UpgradeParts.Capabilities, "common/ST.Demo.Common.Infrastructure",
            "common/ST.Demo.Common.Web"]);
    }

    [Test]
    public void AProjectOfCommon_GoesBeforeTheCapabilitiesATypeLeavesToIt()
    {
        string[] paths = ["src/common/ST.Demo.Common.Domain/ST.Demo.Common.Domain.csproj", "src/common/ST.Demo.Common.Domain/d.cs",
            "src/capabilities/ST.Demo.Capabilities.Analytics.ClickHouse/ST.Demo.Capabilities.Analytics.ClickHouse.csproj",
            "src/capabilities/ST.Demo.Capabilities.Analytics.ClickHouse/c.cs"];
        var references = new Dictionary<string, IReadOnlySet<string>>
        {
            [UpgradeParts.Capabilities] = new HashSet<string> { "common/ST.Demo.Common.Domain" },
        };

        UpgradeParts.In(paths, references: references).ShouldBe([UpgradeParts.Shared, "common/ST.Demo.Common.Domain", UpgradeParts.Capabilities]);
    }

    [Test]
    public void APathOfNoPartOfTheUpgrade_GoesWithTheSharedPart_AndAPartOfTheUpgradeWaitsForItsTurn()
    {
        var map = PartMap.Of(["src/common/ST.Demo.Common/ST.Demo.Common.csproj", "src/common/ST.Demo.Common.Domain/ST.Demo.Common.Domain.csproj",
            "src/common/ST.Demo.Common.Web/ST.Demo.Common.Web.csproj"]);
        var step = new PartStep(new HashSet<string>(), UpgradeParts.Shared, [UpgradeParts.Shared, "common/ST.Demo.Common", "common/ST.Demo.Common.Domain", Orders], Map: map);

        step.InDoneOrThis("src/common/ST.Demo.Common.Domain/d.cs").ShouldBeFalse();
        step.InDoneOrThis("src/common/ST.Demo.Common.Web/w.cs").ShouldBeTrue();
        step.InDoneOrThis("src/common/ST.Demo.Common/c.cs").ShouldBeFalse();
    }

    [Test]
    public void ARun_TakesTheFirstPartLeft_OrTheOneNamed_AndTheSharedOneGoesFirst()
    {
        IReadOnlyList<string> parts = [UpgradeParts.Shared, UpgradeParts.Capabilities, "common/ST.Demo.Common", Billing, Orders];
        string[] shared = [UpgradeParts.Shared, UpgradeParts.Capabilities, "common/ST.Demo.Common"];

        UpgradeParts.Next(parts, [], null).ShouldBe(UpgradeParts.Shared);
        UpgradeParts.Next(parts, [UpgradeParts.Shared], null).ShouldBe(UpgradeParts.Capabilities);
        UpgradeParts.Next(parts, shared, null).ShouldBe(Billing);
        UpgradeParts.Next(parts, shared, "Orders").ShouldBe(Orders);
        Should.Throw<InvalidOperationException>(() => UpgradeParts.Next(parts, [UpgradeParts.Shared], "Orders")).Message.ShouldContain("shared parts go first");
        Should.Throw<InvalidOperationException>(() => UpgradeParts.Next(parts, [UpgradeParts.Shared], "shared")).Message.ShouldContain("merged already");
        Should.Throw<ArgumentException>(() => UpgradeParts.Next(parts, [], "Stock")).Message.ShouldContain("no part of this upgrade");
        UpgradeParts.Next(parts, [], "Shared").ShouldBe(UpgradeParts.Shared);
        Should.Throw<InvalidOperationException>(() => UpgradeParts.Next(parts, [.. parts], "Orders")).Message.ShouldContain("without --part Orders, finishes it");
    }

    [Test]
    public void APartNamedByTheEndOfItsName_IsTakenOnlyWhenNoOtherPartEndsSo()
    {
        IReadOnlyList<string> parts = [UpgradeParts.Shared, UpgradeParts.Capabilities, "ST.Billing.Orders", Orders];
        string[] shared = [UpgradeParts.Shared, UpgradeParts.Capabilities];

        Should.Throw<ArgumentException>(() => UpgradeParts.Next(parts, shared, "Orders")).Message
            .ShouldBe($"--part Orders names ST.Billing.Orders, {Orders}: name one of them in full.");
        UpgradeParts.Next(parts, shared, Orders).ShouldBe(Orders);
        UpgradeParts.Next(parts, shared, "Billing.Orders").ShouldBe("ST.Billing.Orders");
    }

    [Test]
    public void TheFoldersOfAnIde_BesideAllSln_AreNoParts_AndASolutionWithoutCapabilitiesHasNoSuchPart()
    {
        var root = Tree(($"src/services/{Orders}/a.cs", "x"), ("src/services/.vs/ST/v17/.suo", "x"), ("src/services/.idea/workspace.xml", "x"));

        UpgradeParts.In(Folders.RelativeFiles(root)).ShouldBe([UpgradeParts.Shared, Orders]);
    }

    [Test]
    public void AnUpgrade_GoesAPartAtATime_UnlessAllAtOnce_AnOptionOfUpgradeOnly()
    {
        Options.Parse("upgrade", ["--yes"]).AllAtOnce.ShouldBeFalse();
        Options.Parse("upgrade", ["--all-at-once"]).AllAtOnce.ShouldBeTrue();
        Options.Parse("upgrade", ["--all-at-once"]).TemplateArgs.ShouldBeEmpty();
        Should.Throw<ArgumentException>(() => Options.Parse("new", ["--all-at-once"])).Message.ShouldContain("options of dotskit upgrade");
        Should.Throw<ArgumentException>(() => Options.Parse("new", ["--part", "Orders"])).Message.ShouldContain("options of dotskit upgrade");
        Should.Throw<ArgumentException>(() => Options.Parse("upgrade", ["--all-at-once", "--part", "Orders"])).Message.ShouldContain("leave out one of them");
    }

    [Test]
    public void TheTreeOfAStep_TakesTheNextFilesOfItsParts_AndTheBaseFilesOfTheRest()
    {
        var baseDir = Tree(("Directory.Build.props", "base"), ($"src/services/{Orders}/a.cs", "base"), ($"src/services/{Orders}/gone.cs", "base"),
            ($"src/services/{Billing}/b.cs", "base"));
        var nextDir = Tree(("Directory.Build.props", "next"), ($"src/services/{Orders}/a.cs", "next"), ($"src/services/{Orders}/new.cs", "next"),
            ($"src/services/{Billing}/b.cs", "next"));
        var step = new PartStep(new HashSet<string> { UpgradeParts.Shared }, Orders, Map: PartMap.Of([]));

        var tree = Folders.Overlay(baseDir, nextDir, step.InDoneOrThis);

        Read(tree, "Directory.Build.props").ShouldBe("next");
        Read(tree, $"src/services/{Orders}/a.cs").ShouldBe("next");
        Read(tree, $"src/services/{Orders}/new.cs").ShouldBe("next");
        File.Exists(Path.Combine(tree, $"src/services/{Orders}/gone.cs")).ShouldBeFalse();
        Read(tree, $"src/services/{Billing}/b.cs").ShouldBe("base");
    }

    [Test]
    public void TheManifest_KeepsThePartsMerged_AndTheLastMovesTheVersion()
    {
        var manifest = new Manifest { Template = "2.0.0", Solution = ["--NamespaceRoot", "ST"], Services = [["--ServiceNameOrCustom", "Orders"]] };

        string[] parts = [UpgradeParts.Shared, "common/ST.Demo.Common.Domain", Orders];
        var between = Manifest.Parse(manifest.WithPartMerged("2.7.0", UpgradeParts.Shared, last: false, parts).Serialize());
        var done = between.WithPartMerged("2.7.0", Orders, last: true, parts);
        var again = between.WithPartMerged("2.7.0", UpgradeParts.Shared, last: false, parts);

        again.Upgrade!.Done.ShouldBe([UpgradeParts.Shared]);
        between.Upgrade!.Parts.ShouldBe(parts);
        between.Serialize().ShouldContain("\"_comment_parts\"");

        between.Template.ShouldBe("2.0.0");
        between.Upgrade!.To.ShouldBe("2.7.0");
        between.Upgrade.Done.ShouldBe([UpgradeParts.Shared]);
        between.Serialize().ShouldContain("\"_comment_upgrade\"");
        done.Template.ShouldBe("2.7.0");
        done.Upgrade.ShouldBeNull();
        done.Serialize().ShouldNotContain("upgrade\"");
    }

    [Test]
    public void TheManifestOfAStoppedPart_KeepsItOutOfDone_UntilItsMergeIsCommitted()
    {
        var manifest = new Manifest { Template = "2.0.0", Solution = ["--NamespaceRoot", "ST"], Services = [["--ServiceNameOrCustom", "Orders"]] };

        string[] parts = [UpgradeParts.Shared, "common/ST.Demo.Common.Domain", Orders];
        var between = Manifest.Parse(manifest.WithPartMerged("2.7.0", UpgradeParts.Shared, last: false, parts).Serialize());
        var stopped = Manifest.Parse(between.WithPartInConflict("2.7.0", parts).Serialize());

        stopped.Template.ShouldBe("2.0.0");
        stopped.Upgrade!.To.ShouldBe("2.7.0");
        stopped.Upgrade.Parts.ShouldBe(parts);
        stopped.Upgrade.Done.ShouldBe([UpgradeParts.Shared], "the part in conflict is no part of Done until its merge is committed");
        stopped.Serialize().ShouldContain("\"_comment_upgrade\"");
    }

    /// <summary>
    /// ADR-010: a file the tree does not place - one under src that is no project, as Directory.Packages.props - is the
    /// shared part when the registry names it, and a path the registry names neither stops the run instead of being
    /// merged silently into the shared part.
    /// </summary>
    [Test]
    public void APathTheTreeDoesNotPlace_IsSharedWhenTheRegistryNamesIt_AndStopsTheRunWhenItDoesNot()
    {
        string[] paths = ["src/Directory.Packages.props", "src/package-versions/postgres.props", "Directory.Build.props"];
        // The masks of the template's registry, narrowed to the paths of this test.
        static bool Named(string path) => path is "src/Directory.Packages.props" or "src/package-versions/postgres.props" or "Directory.Build.props";

        UpgradeParts.In(paths, Named).ShouldBe([UpgradeParts.Shared], "every path is one the tree does not place, and the registry answers for each");
        var why = Should.Throw<InvalidOperationException>(() => UpgradeParts.In([.. paths, "src/not-registered/thing.props"], Named));
        why.Message.ShouldContain("src/not-registered/thing.props falls into no part");
        why.Message.ShouldContain(Layout.ProtectedFilesLocalPath, customMessage: "the error says where the entry goes");
    }

    /// <summary>The solution file is the shared part by the shape of the tree, with no word of the registry needed.</summary>
    [Test]
    public void TheSolutionFile_IsShared_WithoutTheRegistry()
    {
        UpgradeParts.In(["src/services/ST.Demo.All.sln", "src/services/ST.Demo.Orders/a.cs"], path => false)
            .ShouldBe([UpgradeParts.Shared, Orders]);
    }

    private static string Tree(params (string Path, string Text)[] files)
    {
        var root = Folders.NewTemp("parts");
        foreach (var (path, text) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, path))!);
            File.WriteAllText(Path.Combine(root, path), text);
        }

        return root;
    }

    private static string Read(string root, string path) => File.ReadAllText(Path.Combine(root, path));
}
