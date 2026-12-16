using DotsKit.Solutions;

namespace DotsKit.Tests.Solutions;

/// <summary>
/// The repair of an upgrade for the types the template moved (#117): the index of where a type lives, the namespaces
/// the template gave up, the repairs a build's errors ask for, and the using lines they write.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class ReferenceRepairTests
{
    private const string Root = "/s";
    private const string Common = "src/common/ST.Demo.Common/ST.Demo.Common.csproj";
    private const string Framework = "src/framework/ST.Demo.Framework.Events/ST.Demo.Framework.Events.csproj";
    private const string Orders = "/s/src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.csproj";
    private const string OrderFile = "/s/src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs";

    private static readonly TypeIndex Before = TypeIndex.Of([
        (Common, "namespace ST.Demo.Common.Events;\n\npublic sealed class DomainEvent;\n"),
        (Common, "namespace ST.Demo.Common\n{\n    public static class Marker { }\n}\n"),
    ]);

    private static readonly TypeIndex After = TypeIndex.Of([
        (Framework, "namespace ST.Demo.Framework.Events;\n\npublic sealed class DomainEvent;\n"),
        (Common, "namespace ST.Demo.Common\n{\n    public static class Marker { }\n}\n"),
    ]);

    private static BuildError Error(string code, string message) => new(OrderFile, code, message, Orders);

    /// <summary>Order.cs as the team wrote it, with the using of the namespace the template gave up.</summary>
    private static string Text(string file) =>
        file == OrderFile ? "using System;\nusing ST.Demo.Common.Events;\n\nnamespace ST.Demo.Orders.Domain;\n\npublic sealed class Order\n{\n    public DomainEvent? Last { get; set; }\n}\n" : "";

    [Test]
    public void TheIndex_HoldsThePublicTypes_WithTheirProjectAndNamespace_AndLeavesOutTheInternalOnes()
    {
        var index = TypeIndex.Of([(Common, "namespace ST.Demo.Common;\n\npublic sealed record Money(decimal Amount);\npublic interface IClock { }\ninternal sealed class Hidden { }\n")]);

        index.Find("Money").ShouldBe([new TypeHome("Money", "ST.Demo.Common", Common)]);
        index.Find("IClock").ShouldHaveSingleItem();
        index.Find("Hidden").ShouldBeEmpty();
    }

    [Test]
    public void AMovedType_IsFollowedToItsNewHome_AndAKeptOneIsNoMove()
    {
        var map = TypeMap.Between(Before, After);

        map.Moves.ShouldBe([new TypeMove(
            new TypeHome("DomainEvent", "ST.Demo.Common.Events", Common),
            new TypeHome("DomainEvent", "ST.Demo.Framework.Events", Framework))]);
        map.OutOf("ST.Demo.Common.Events").ShouldHaveSingleItem();
        map.OutOf("ST.Demo.Common").ShouldBeEmpty();
    }

    [Test]
    public void AServicesCopyOfAMovedType_LeadsToItsOwnServiceOnly()
    {
        const string ordersApp = "src/services/ST.Demo.Orders/ST.Demo.Orders.Application/ST.Demo.Orders.Application.csproj";
        const string ordersDomain = "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.csproj";
        const string billingApp = "src/services/ST.Demo.Billing/ST.Demo.Billing.Application/ST.Demo.Billing.Application.csproj";
        const string billingDomain = "src/services/ST.Demo.Billing/ST.Demo.Billing.Domain/ST.Demo.Billing.Domain.csproj";
        const string ordersFile = "/s/src/services/ST.Demo.Orders/ST.Demo.Orders.API/Endpoint.cs";
        const string ordersApi = "/s/src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj";
        var before = TypeIndex.Of([
            (ordersApp, "namespace ST.Demo.Orders.Application.Events;\npublic class Handler { }\n"),
            (billingApp, "namespace ST.Demo.Billing.Application.Events;\npublic class Handler { }\n"),
        ]);
        var after = TypeIndex.Of([
            (ordersDomain, "namespace ST.Demo.Orders.Domain.Events;\npublic class Handler { }\n"),
            (billingDomain, "namespace ST.Demo.Billing.Domain.Events;\npublic class Handler { }\n"),
        ]);
        var map = TypeMap.Between(before, after);

        const string endpoint = "using ST.Demo.Orders.Application.Events;\n\npublic class Endpoint\n{\n    public Handler? H { get; set; }\n}\n";
        var given = ReferenceRepairs.Decide(
            [new BuildError(ordersFile, "CS0234", "The type or namespace name 'Events' does not exist in the namespace 'ST.Demo.Orders.Application'", ordersApi)],
            map, Root, _ => endpoint);
        var type = ReferenceRepairs.Decide(
            [new BuildError(ordersFile, "CS0246", "The type or namespace name 'Handler' could not be found", ordersApi)], map, Root, _ => endpoint);
        var teams = ReferenceRepairs.Decide(
            [new BuildError(ordersFile, "CS0246", "The type or namespace name 'Handler' could not be found", ordersApi)], map, Root,
            _ => "using ST.Demo.Orders.Team;\n\npublic class Endpoint\n{\n    public Handler? H { get; set; }\n}\n");

        Repair[] expected = [new AddReference(Path.GetFullPath(ordersApi), Path.GetFullPath(Path.Combine(Root, ordersDomain)))];
        given.ShouldBe([new ReplaceUsing(ordersFile, "ST.Demo.Orders.Application.Events", "ST.Demo.Orders.Domain.Events"), .. expected]);
        type.ShouldBe([new AddUsing(ordersFile, "ST.Demo.Orders.Domain.Events"), .. expected]);
        teams.ShouldBeEmpty();
    }

    [Test]
    public void AnErrorInAnotherLocale_IsReadByItsQuotedNames()
    {
        // MSBuild quotes with double quotes and writes the message in the machine's locale, here Russian.
        // The file declares the type's old namespace itself - the reference needs no using - as the same-namespace
        // files a move breaks: PostgresDbTestExecutionContext and the moved ServiceDbTestExecutionContext.
        var localized = ReferenceRepairs.Decide(
            [new BuildError(OrderFile, "CS0246", "Не удалось найти тип или имя пространства имен \"DomainEvent\" (возможно, отсутствует директива using или ссылка на сборку).", Orders)],
            Split, Root, _ => "namespace ST.Demo.Common.Events;\npublic class Order\n{\n}\n");

        localized.ShouldBe([new AddUsing(OrderFile, "ST.Demo.Common.Domain.Events"),
            new AddReference(Path.GetFullPath(Orders), Path.GetFullPath(Path.Combine(Root, CommonDomain)))]);
    }

    [Test]
    public void AnExtensionMethodThatMoved_IsFollowedByItsName()
    {
        // MSBuild names the receiver first, the method second, in the machine's locale.
        var extensions = TypeMap.Between(
            TypeIndex.Of([(Common, "namespace ST.Demo.Common.Tests;\npublic static class Setup\n{\n    public static IServiceCollection AddDomainEvents(this IServiceCollection services) => services;\n}\n")]),
            TypeIndex.Of([(Framework, "namespace ST.Demo.Framework.Testing;\npublic static class Setup\n{\n    public static IServiceCollection AddDomainEvents(this IServiceCollection services) => services;\n}\n")]));
        var services = Path.Combine(Root, "src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj");

        var repairs = ReferenceRepairs.Decide(
            [new BuildError(OrderFile, "CS1061", "\"IServiceCollection\" не содержит определения \"AddDomainEvents\"", services)],
            extensions, Root, _ => "namespace ST.Demo.Common.Tests.Integration;\npublic class Endpoint\n{\n}\n");

        repairs.ShouldBe([new AddUsing(OrderFile, "ST.Demo.Framework.Testing"),
            new AddReference(Path.GetFullPath(services), Path.GetFullPath(Path.Combine(Root, Framework)))]);
    }

    [Test]
    public void AUsingOfAGivenUpNamespace_IsReplaced_AndTheProjectItsTypesWentToIsReferenced()
    {
        var repairs = ReferenceRepairs.Decide(
            [Error("CS0234", "The type or namespace name 'Events' does not exist in the namespace 'ST.Demo.Common' (are you missing an assembly reference?)")],
            TypeMap.Between(Before, After), Root, Text);

        repairs.ShouldBe([
            new ReplaceUsing(OrderFile, "ST.Demo.Common.Events", "ST.Demo.Framework.Events"),
            new AddReference(Path.GetFullPath(Orders), Path.GetFullPath(Path.Combine(Root, Framework))),
        ]);
    }

    [Test]
    public void TheCompilersFirstMissingSegment_FindsTheFilesUsingOfAGivenUpNamespace()
    {
        var repairs = ReferenceRepairs.Decide(
            [Error("CS0234", "The type or namespace name 'Common' does not exist in the namespace 'ST.Demo' (are you missing an assembly reference?)")],
            TypeMap.Between(Before, After), Root, Text);

        repairs.ShouldContain(new ReplaceUsing(OrderFile, "ST.Demo.Common.Events", "ST.Demo.Framework.Events"));
    }

    [Test]
    public void AUsingOfAGivenUpNamespace_IsRepairedFromTheText_BeforeAnyBuild_AndAKeptOneIsLeft()
    {
        var files = new[]
        {
            new SourceFile(OrderFile, Orders, ["System", "ST.Demo.Common.Events", "ST.Demo.Common"], ["ST.Demo.Orders.Domain"]),
            new SourceFile("/s/src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Other.cs", Orders, ["ST.Demo.Common"], []),
        };

        ReferenceRepairs.FromText(files, TypeMap.Between(Before, After), Root).ShouldBe([
            new ReplaceUsing(OrderFile, "ST.Demo.Common.Events", "ST.Demo.Framework.Events"),
            new AddReference(Path.GetFullPath(Orders), Path.GetFullPath(Path.Combine(Root, Framework))),
        ]);
    }

    private const string CommonDomain = "src/common/ST.Demo.Common.Domain/ST.Demo.Common.Domain.csproj";
    private const string CommonInfrastructure = "src/common/ST.Demo.Common.Infrastructure/ST.Demo.Common.Infrastructure.csproj";

    /// <summary>2.x Common.Events holds two types; the next version takes them apart, to the domain and the infrastructure.</summary>
    private static readonly TypeMap Split = TypeMap.Between(
        TypeIndex.Of([
            (Common, "namespace ST.Demo.Common.Events;\n\npublic sealed class DomainEvent;\npublic static class EventDispatcher { }\n"),
        ]),
        TypeIndex.Of([
            (CommonDomain, "namespace ST.Demo.Common.Domain.Events;\n\npublic sealed class DomainEvent;\n"),
            (CommonInfrastructure, "namespace ST.Demo.Common.Infrastructure.Events;\n\npublic static class EventDispatcher { }\n"),
        ]));

    [Test]
    public void AFileGetsTheDestinationsOfTheTypesItNames_NotEveryDestinationOfItsUsing()
    {
        var files = new[]
        {
            new SourceFile(OrderFile, Orders, ["ST.Demo.Common.Events"], ["ST.Demo.Orders.Domain"],
                "using ST.Demo.Common.Events;\n\nnamespace ST.Demo.Orders.Domain;\n\npublic sealed class Order\n{\n    public DomainEvent? Last { get; set; }\n    // EventDispatcher in a comment does not count\n    public string Kind = \"EventDispatcher\";\n}\n"),
        };

        ReferenceRepairs.FromText(files, Split, Root).ShouldBe([
            new ReplaceUsing(OrderFile, "ST.Demo.Common.Events", "ST.Demo.Common.Domain.Events"),
            new AddReference(Path.GetFullPath(Orders), Path.GetFullPath(Path.Combine(Root, CommonDomain))),
        ]);
    }

    [Test]
    public void AFileThatNamesNoMovedType_AsOneUsingExtensionMethodsOnly_GetsEveryDestination()
    {
        var files = new[]
        {
            new SourceFile(OrderFile, Orders, ["ST.Demo.Common.Events"], ["ST.Demo.Orders.Domain"],
                "using ST.Demo.Common.Events;\n\nnamespace ST.Demo.Orders.Domain;\n\npublic sealed class Order\n{\n    public void Raise(object e) => e.Dispatch();\n}\n"),
        };

        var repairs = ReferenceRepairs.FromText(files, Split, Root);

        repairs.OfType<ReplaceUsing>().Select(r => r.With).ShouldBe(["ST.Demo.Common.Domain.Events", "ST.Demo.Common.Infrastructure.Events"], ignoreOrder: true);
        repairs.OfType<AddReference>().Count().ShouldBe(2);
    }

    [Test]
    public void ATypeDeleted_BesideANamesakeTheBaseAlreadyHad_IsNoMove()
    {
        var before = TypeIndex.Of([
            (Common, "namespace ST.Demo.Common.Events;\n\npublic sealed class Marker;\n"),
            (CommonDomain, "namespace ST.Demo.Common.Domain;\n\npublic sealed class Marker;\n"),
        ]);
        var after = TypeIndex.Of([
            (CommonDomain, "namespace ST.Demo.Common.Domain;\n\npublic sealed class Marker;\n"),
        ]);

        TypeMap.Between(before, after).Moves.ShouldBeEmpty();
    }

    [Test]
    public void AGivenUpNamespace_ThatTheTeamsCodeStillDeclares_IsLeftToTheBuild()
    {
        var files = new[]
        {
            new SourceFile(OrderFile, Orders, ["ST.Demo.Common.Events"], []),
            new SourceFile("/s/src/common/ST.Demo.Common/Events/OrderShipped.cs", "/s/" + Common, [], ["ST.Demo.Common.Events"]),
        };

        ReferenceRepairs.FromText(files, TypeMap.Between(Before, After), Root).ShouldBeEmpty();
    }

    [Test]
    public void TheNamespacesAFileDeclares_FileScopedOrInABlock_AreRead()
    {
        UsingLines.Declared("using System;\r\n\r\nnamespace A.B;\r\n").ShouldBe(["A.B"]);
        UsingLines.Declared("namespace C\n{\n    namespace D { }\n}\n").ShouldBe(["C"]);
    }

    [Test]
    public async Task BeforeTheBuild_AFileTheRulesHold_IsLeftAlone_AsTheUpgradeWritesNoLineOfIt()
    {
        // ADR-009, "Ignoring on upgrade": a rule of .dotskitignore holds the file for good, and a repair that replaced a
        // using of a moved type there would write the file the team keeps out of the upgrade's reach.
        var root = Io.Folders.NewTemp("repair-held");
        const string given = "using ST.Demo.Common.Events;\n";
        string Put(string path)
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, given);
            return Path.GetFullPath(full);
        }
        Put(Orders[3..]);
        Put("src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs");
        var free = Put("src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Free.cs");
        var writer = new RecordingWriter();

        await new ReferenceRepair(writer, new NoBuilder(), new SolutionTypesOnDisk()).BeforeBuildAsync(root, TypeMap.Between(Before, After), [], CancellationToken.None,
            held: new HashSet<string> { "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs" });

        writer.Repairs.OfType<ReplaceUsing>().Select(r => r.File).ShouldBe([free]);
    }

    /// <summary>
    /// Two projects in one folder name no single project, so a using the repair would write has no certain target. The
    /// file is left alone and the repair says which, instead of dropping it silently: before this, every file of such
    /// a folder disappeared from the repair with no line in the output.
    /// </summary>
    [Test]
    public async Task AFileOfAFolderWithTwoProjects_IsLeftAlone_AndTheRepairNamesIt()
    {
        var root = Io.Folders.NewTemp("repair-two-projects");
        const string given = "using ST.Demo.Common.Events;\n";
        foreach (var path in new[]
        {
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.csproj",
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.net8.csproj",
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs",
        })
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, given);
        }

        var writer = new RecordingWriter();
        var repair = new ReferenceRepair(writer, new NoBuilder(), new SolutionTypesOnDisk());
        var notes = new List<string>();

        await repair.BeforeBuildAsync(root, TypeMap.Between(Before, After), [], CancellationToken.None, notes: notes);

        writer.Repairs.ShouldBeEmpty("no project names the file, so no using of it is written");
        notes.ShouldHaveSingleItem().ShouldContain("holds ST.Demo.Orders.Domain.csproj and ST.Demo.Orders.Domain.net8.csproj");
    }

    /// <summary>
    /// The index and the graph of the solution come through the seam, not from the tree (ADR-010, the inferred
    /// compensation): a type the tree has nowhere is repaired by the data the caller supplies, and the disk reading
    /// stays behind the one class that does it.
    /// </summary>
    [Test]
    public async Task TheTypesACompensationDecidesBy_ComeThroughTheSeam_NotFromTheTree()
    {
        var root = Io.Folders.NewTemp("repair-seam");
        var project = Path.Combine(root, Orders[3..]);
        var file = Path.Combine(root, OrderFile[3..]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "namespace X;\n");
        File.WriteAllText(project, "<Project />");
        var failed = new Io.ProcessResult(1, $"{file}(1,7): error CS0246: The type or namespace name \"IUnitOfWork\" could not be found [{project}]\n", "");
        var seam = new TypesFrom([(Common, "namespace ST.Demo.Common;\n\npublic interface IUnitOfWork;\n")]);
        var writer = new RecordingWriter();

        await new ReferenceRepair(writer, new Builds(), seam).RunAsync(root, TypeMap.Between(Before, After), failed, CancellationToken.None);

        seam.Asked.ShouldBe(root, "the repair asks the seam for the solution's types, whatever the tree holds");
        seam.Times.ShouldBe(1, "read once, before the first round: the index does not change and the graph grows in memory");
        writer.Repairs.ShouldContain(new AddReference(Path.GetFullPath(project), Path.GetFullPath(Path.Combine(root, Common))));
    }

    /// <summary>
    /// A round's reference joins the graph the next round checks cycles against, without the tree being read again:
    /// the rounds after the first see the edge the first wrote.
    /// </summary>
    [Test]
    public void AReferenceARoundWrote_JoinsTheGraph_TheNextRoundChecksAgainst()
    {
        var graph = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["src/a/a.csproj"] = new HashSet<string>(StringComparer.Ordinal) { "src/b/b.csproj" },
        };
        List<Repair> round = [new AddReference(Path.Combine(Root, "src/c/c.csproj"), Path.Combine(Root, "src/a/a.csproj"))];

        var grown = SolutionGraph.With(graph, round, Root);

        grown["src/c/c.csproj"].ShouldBe(["src/a/a.csproj"]);
        grown["src/a/a.csproj"].ShouldBe(["src/b/b.csproj"]);
        graph.ContainsKey("src/c/c.csproj").ShouldBeFalse();
    }

    /// <summary>The types of the solution as a caller supplies them, recording the root it was asked for and how many
    /// times it was asked: the index and the graph are read once, not per round.</summary>
    private sealed class TypesFrom((string Project, string Text)[] sources) : ISolutionTypes
    {
        public string? Asked { get; private set; }

        public int Times { get; private set; }

        public SolutionTypes Of(string root)
        {
            Asked = root;
            Times++;
            return new(TypeIndex.Of(sources), new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal), []);
        }
    }

    private sealed class RecordingWriter : IRepairWriter
    {
        public List<Repair> Repairs { get; } = [];

        public Task<IReadOnlyList<Repair>> ApplyAsync(IReadOnlyList<Repair> repairs, CancellationToken ct)
        {
            Repairs.AddRange(repairs);
            return Task.FromResult<IReadOnlyList<Repair>>([]);
        }
    }

    [Test]
    public async Task BeforeTheBuild_AFileInConflict_AFileOfAProjectInConflict_AndAFolderOfTwoProjects_AreLeftAlone()
    {
        var root = Io.Folders.NewTemp("repair-before");
        const string given = "using ST.Demo.Common.Events;\n";
        string Put(string path, string text)
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
            return Path.GetFullPath(full);
        }
        Put(Orders[3..], "<Project />");
        Put("src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs", given);
        var free = Put("src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Free.cs", given);
        Put("src/services/ST.Demo.Orders/ST.Demo.Orders.Api/ST.Demo.Orders.Api.csproj", "<Project />");
        Put("src/services/ST.Demo.Orders/ST.Demo.Orders.Api/Api.cs", given);
        Put("src/services/ST.Demo.Orders/ST.Demo.Orders.Twin/A.csproj", "<Project />");
        Put("src/services/ST.Demo.Orders/ST.Demo.Orders.Twin/B.csproj", "<Project />");
        Put("src/services/ST.Demo.Orders/ST.Demo.Orders.Twin/Twin.cs", given);
        var writer = new RecordingWriter();

        await new ReferenceRepair(writer, new NoBuilder(), new SolutionTypesOnDisk()).BeforeBuildAsync(root, TypeMap.Between(Before, After),
            ["src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs", "src/services/ST.Demo.Orders/ST.Demo.Orders.Api/ST.Demo.Orders.Api.csproj"],
            CancellationToken.None);

        writer.Repairs.OfType<ReplaceUsing>().Select(r => r.File).ShouldBe([free]);
    }

    [Test]
    public void ATypeNotFound_ThatTheTemplateHasInOnePlace_GetsItsNamespaceAndProject_EvenWhenGeneric()
    {
        var repairs = ReferenceRepairs.Decide(
            [Error("CS0246", "The type or namespace name 'DomainEvent<>' could not be found (are you missing a using directive or an assembly reference?)")],
            TypeMap.Between(Before, After), Root, Text);

        repairs.ShouldBe([
            new AddUsing(OrderFile, "ST.Demo.Framework.Events"),
            new AddReference(Path.GetFullPath(Orders), Path.GetFullPath(Path.Combine(Root, Framework))),
        ]);
    }

    [Test]
    public void ATypeTheTemplateDidNotMove_OrMovedToTwoHomes_AndAnErrorOfAnotherKind_AreLeftToAPerson()
    {
        var before = TypeIndex.Of([(Common, "namespace A;\npublic class Clash { }\n")]);
        var after = TypeIndex.Of([(Framework, "namespace B;\npublic class Clash { }\n"), ("src/capabilities/X/X.csproj", "namespace C;\npublic class Clash { }\n")]);

        ReferenceRepairs.Decide([
            Error("CS0246", "The type or namespace name 'Clash' could not be found"),
            Error("CS0246", "The type or namespace name 'Marker' could not be found"),
            Error("CS0246", "The type or namespace name 'Unknown' could not be found"),
            Error("CS0103", "The name 'x' does not exist in the current context"),
        ], TypeMap.Between(before, after), Root, Text).ShouldBeEmpty();
        ReferenceRepairs.Decide([Error("CS0246", "The type or namespace name 'Marker' could not be found")], TypeMap.Between(Before, After), Root, Text)
            .ShouldBeEmpty();
    }

    [Test]
    public void AnErrorOfAProjectOfSeveralFrameworks_NamesTheProjectFile()
    {
        var error = BuildErrors.Parse("/s/A/X.cs(3,7): error CS0246: The type or namespace name 'T' could not be found [/s/A/A.csproj::TargetFramework=net8.0]\n").Single();

        error.Project.ShouldBe("/s/A/A.csproj");
    }

    [Test]
    public void TypeIndexRead_ToleratesTwoProjectFilesInOneFolder()
    {
        var root = Io.Folders.NewTemp("two-csproj");
        var folder = Path.Combine(root, "src/common/Demo");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Demo.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(folder, "Demo.Backup.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(folder, "Thing.cs"), "namespace Demo;\npublic sealed class Thing {}\n");

        var index = TypeIndex.Read(root);

        index.Find("Thing").Count.ShouldBe(2);
    }

    private sealed class FailingWriter : IRepairWriter
    {
        public Task<IReadOnlyList<Repair>> ApplyAsync(IReadOnlyList<Repair> repairs, CancellationToken ct) =>
            throw new IOException("The file Order.cs is locked by another process.");
    }

    private sealed class NoBuilder : IBuilder
    {
        public Task<Io.ProcessResult> BuildAsync(string root, CancellationToken ct) => throw new InvalidOperationException("No build after a failed write.");
    }

    private sealed class Builds : IBuilder
    {
        public Task<Io.ProcessResult> BuildAsync(string root, CancellationToken ct) => Task.FromResult(new Io.ProcessResult(0, "", ""));
    }

    /// <summary>A writer that applies what it is given, as the real one does: the queue commits what was applied.</summary>
    private sealed class ApplyingWriter : IRepairWriter
    {
        public Task<IReadOnlyList<Repair>> ApplyAsync(IReadOnlyList<Repair> repairs, CancellationToken ct) =>
            Task.FromResult(repairs);
    }

    /// <summary>A builder whose first rebuild still fails with the next error, and whose second succeeds: two rounds.</summary>
    private sealed class FailsOnce : IBuilder
    {
        private readonly Io.ProcessResult next;
        public FailsOnce(Io.ProcessResult next) => this.next = next;
        public int Calls { get; private set; }
        public Task<Io.ProcessResult> BuildAsync(string root, CancellationToken ct) =>
            Task.FromResult(++Calls == 1 ? next : new Io.ProcessResult(0, "", ""));
    }

    [Test]
    public async Task TheTemplatesFilesOfAPartNotMergedYet_AreRepairedToo_WhenTheBuildNamesThem_TheTypeIsGoneFromItsOldHome()
    {
        var root = Io.Folders.NewTemp("repair-waiting");
        var templates = Path.Combine(root, "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs");
        var teams = Path.Combine(root, "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Refund.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(templates)!);
        File.WriteAllText(templates, "using ST.Demo.Common.Events;\n");
        File.WriteAllText(teams, "using ST.Demo.Common.Events;\n");
        var project = Path.Combine(root, Orders[3..]);
        var failed = new Io.ProcessResult(1,
            $"{templates}(1,7): error CS0246: The type or namespace name 'DomainEvent' could not be found [{project}]\n"
            + $"{teams}(1,7): error CS0246: The type or namespace name 'DomainEvent' could not be found [{project}]\n", "");
        var writer = new RecordingWriter();

        // An error of a file of a part not merged yet means the type's new home is merged already: the repair
        // retargets the file, and the merge of its own part brings both sides in line with it.
        await new ReferenceRepair(writer, new Builds(), new SolutionTypesOnDisk()).RunAsync(root, TypeMap.Between(Before, After), failed, CancellationToken.None);

        var files = writer.Repairs.Select(RepairReport.FileOf).ToList();
        files.ShouldContain(teams);
        files.ShouldContain(templates);
    }

    [Test]
    public async Task AWriteThatFails_StopsTheRepair_WithItsReason_AndTheBuildItHad()
    {
        // The repair reads the file's usings: Order.cs of a solution on disk.
        var root = Io.Folders.NewTemp("repair-stop");
        var file = Path.Combine(root, "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "using ST.Demo.Common.Events;\n");
        var failed = new Io.ProcessResult(1, $"{file}(1,7): error CS0246: The type or namespace name 'DomainEvent' could not be found [{Path.Combine(root, Orders[3..])}]\n", "");

        var result = await new ReferenceRepair(new FailingWriter(), new NoBuilder(), new SolutionTypesOnDisk()).RunAsync(root, TypeMap.Between(Before, After), failed, CancellationToken.None);

        result.Build.ShouldBe(failed);
        result.Applied.ShouldBeEmpty();
        result.Stopped.ShouldBe("The file Order.cs is locked by another process.");
    }

    [Test]
    public void AUsing_GoesAfterTheLastUsing_OnceOnly_KeepingTheLineEndings()
    {
        var text = "using System;\r\nusing ST.Demo.Common;\r\n\r\nnamespace X;\r\n";

        var added = UsingLines.Add(text, "ST.Demo.Framework.Events");

        added.ShouldBe("using System;\r\nusing ST.Demo.Common;\r\nusing ST.Demo.Framework.Events;\r\n\r\nnamespace X;\r\n");
        UsingLines.Add(added, "ST.Demo.Framework.Events").ShouldBe(added);
        UsingLines.Add("namespace X;\n", "N").ShouldBe("using N;\n\nnamespace X;\n");
    }

    [Test]
    public void TheUsingsOfAFile_AreItsNamespaces_WithoutAliasesAndStaticOnes()
    {
        UsingLines.Of("using System;\r\nusing static System.Math;\r\nusing Io = System.IO;\r\nusing ST.Demo.Common;\r\n").ShouldBe(["System", "ST.Demo.Common"]);
        UsingLines.Of("global using ST.Demo.Common.Tests;\n").ShouldBe(["ST.Demo.Common.Tests"]);
    }

    [Test]
    public void AReplacedUsing_TakesTheNewNamespaceInPlace_OrGoesWhenTheFileUsesItAlready()
    {
        UsingLines.Replace("global using Old.Ns;\n", "Old.Ns", "New.Ns").ShouldBe("global using New.Ns;\n");
        UsingLines.Replace("using Old.Ns;\nnamespace X;\n", "Old.Ns", "New.Ns").ShouldBe("using New.Ns;\nnamespace X;\n");
        UsingLines.Replace("using Old.Ns;\nusing New.Ns;\nnamespace X;\n", "Old.Ns", "New.Ns").ShouldBe("using New.Ns;\nnamespace X;\n");
        UsingLines.Replace("using New.A;\nnamespace X;\n", "Old.Ns", "New.B").ShouldBe("using New.A;\nusing New.B;\n\nnamespace X;\n");
    }

    /// <summary>
    /// The compensation queue (ADR-010): each round of a derived repair is committed on its own, after the build that
    /// followed it - two rounds give two commits, and the second is taken from what the first wrote.
    /// </summary>
    [Test]
    public async Task TwoRoundsOfARepair_AreTwoCommits_EachAfterItsBuild()
    {
        var root = Io.Folders.NewTemp("repair-rounds");
        var first = Path.Combine(root, "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs");
        var second = Path.Combine(root, "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Refund.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(first)!);
        File.WriteAllText(first, "using ST.Demo.Common.Events;" + "\n");
        File.WriteAllText(second, "using ST.Demo.Common.Events;" + "\n");
        var project = Path.Combine(root, Orders[3..]);
        // The rounds are bounded by the solution's projects: two projects give the two rounds this test drives.
        File.WriteAllText(Path.Combine(root, Orders[3..]), "<Project />");
        Directory.CreateDirectory(Path.Combine(root, "src/services/ST.Demo.Orders/ST.Demo.Orders.API"));
        File.WriteAllText(Path.Combine(root, "src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj"), "<Project />");
        var failedFirst = new Io.ProcessResult(1, $"{first}(1,7): error CS0246: The type or namespace name 'DomainEvent' could not be found [{project}]" + "\n", "");
        var failedSecond = new Io.ProcessResult(1, $"{second}(1,7): error CS0246: The type or namespace name 'DomainEvent' could not be found [{project}]" + "\n", "");
        var commits = new List<(int Round, int Repairs)>();

        var result = await new ReferenceRepair(new ApplyingWriter(), new FailsOnce(failedSecond), new SolutionTypesOnDisk())
            .RunAsync(root, TypeMap.Between(Before, After), failedFirst, CancellationToken.None,
                commit: (repairs, round) =>
                {
                    commits.Add((round, repairs.Count));
                    return Task.CompletedTask;
                });

        result.Build.Code.ShouldBe(0);
        commits.Select(c => c.Round).ShouldBe([0, 1], "two rounds, two commits, in the order they ran");
        commits[0].Repairs.ShouldBeLessThan(commits[1].Repairs, "each round adds its repairs to what the rounds before it wrote");
        commits[1].Repairs.ShouldBe(result.Applied.Count, "the second commit is taken from what the first wrote - its snapshot holds every repair made");
    }

    /// <summary>
    /// A note names the file as the team knows it, not as a temporary copy of the tree: the tool repairs two copies of
    /// the same tree on every node, and a note holding the copy's absolute path would never collapse with its twin.
    /// </summary>
    [Test]
    public async Task ANoteAboutATwoProjectFolder_NamesThePathInsideTheSolution()
    {
        var root = Io.Folders.NewTemp("repair-note-path");
        foreach (var path in new[]
        {
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.csproj",
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.net8.csproj",
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs",
        })
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, path.EndsWith(".csproj", StringComparison.Ordinal) ? "<Project />" : "using ST.Demo.Common.Events;\n");
        }

        var repair = new ReferenceRepair(new RecordingWriter(), new NoBuilder(), new SolutionTypesOnDisk());
        var notes = new List<string>();
        await repair.BeforeBuildAsync(root, TypeMap.Between(Before, After), [], CancellationToken.None, notes: notes);

        var note = notes.ShouldHaveSingleItem();
        note.ShouldStartWith("src/services/ST.Demo.Orders/");
        note.Contains(root, StringComparison.Ordinal).ShouldBeFalse("a temporary tree's own path is no part of the note");
    }

    /// <summary>
    /// The repair is stateless: each call returns its own notes without accumulating across calls.
    /// </summary>
    [Test]
    public async Task NotesOfACheck_AreThatChecksOwn_AndDoNotGrowWithTheNodesBefore()
    {
        var root = Io.Folders.NewTemp("repair-note-reset");
        foreach (var path in new[]
        {
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.csproj",
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.net8.csproj",
            "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs",
        })
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, path.EndsWith(".csproj", StringComparison.Ordinal) ? "<Project />" : "using ST.Demo.Common.Events;\n");
        }

        var repair = new ReferenceRepair(new RecordingWriter(), new NoBuilder(), new SolutionTypesOnDisk());
        var first = new List<string>();
        var second = new List<string>();
        await repair.BeforeBuildAsync(root, TypeMap.Between(Before, After), [], CancellationToken.None, notes: first);
        await repair.BeforeBuildAsync(root, TypeMap.Between(Before, After), [], CancellationToken.None, notes: second);

        first.ShouldNotBeEmpty();
        second.ShouldBe(first, "the second check's notes are its own, not the run's total");
    }

    /// <summary>
    /// One project, two rounds: a bound of one would stop with the solution a second round settles, so the repair
    /// keeps going below the project count's floor.
    /// </summary>
    [Test]
    public async Task ASingleProject_GetsASecondRound()
    {
        var root = Io.Folders.NewTemp("repair-one-project");
        var first = Path.Combine(root, "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs");
        var second = Path.Combine(root, "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Refund.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(first)!);
        File.WriteAllText(first, "using ST.Demo.Common.Events;\n");
        File.WriteAllText(second, "using ST.Demo.Common.Events;\n");
        // One project only: the derived bound would be a single round without the floor.
        File.WriteAllText(Path.Combine(root, Orders[3..]), "<Project />");
        var project = Path.Combine(root, Orders[3..]);
        var failed = new Io.ProcessResult(1, $"{first}(1,7): error CS0246: The type or namespace name 'DomainEvent' could not be found [{project}]\n", "");
        var secondError = new Io.ProcessResult(1, $"{second}(1,7): error CS0246: The type or namespace name 'DomainEvent' could not be found [{project}]\n", "");
        var commits = new List<int>();

        var result = await new ReferenceRepair(new ApplyingWriter(), new FailsOnce(secondError), new SolutionTypesOnDisk())
            .RunAsync(root, TypeMap.Between(Before, After), failed, CancellationToken.None,
                commit: (_, round) =>
                {
                    commits.Add(round);
                    return Task.CompletedTask;
                });

        result.Build.Code.ShouldBe(0);
        commits.ShouldBe([0, 1], "one project still gets a second round - the first repair can uncover the second error");
    }

    [TestCase("#if DEBUG\nusing System.Diagnostics;\n#endif\n\nnamespace App;\n", "App.Common")]
    [TestCase("namespace App;\n\nclass Sample\n{\n    const string Snippet = \"\"\"\nusing System;\n\"\"\";\n}\n", "App.Common")]
    public void UsingLines_Add_NeverInjectsInsidePreprocessorBlockOrRawStringLiteral(string source, string addedNamespace)
    {
        var edited = UsingLines.Add(source, addedNamespace);

        edited.ShouldStartWith($"using {addedNamespace};\n");
    }

    [Test]
    public void ProjectReferences_HandlesNonSelfClosingAndCommentedOutReferences()
    {
        const string project = "C:/repo/src/A/A.csproj";
        const string referenced = "C:/repo/src/Common/Common.csproj";
        const string nonSelfClosing = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <ProjectReference Include="..\Common\Common.csproj">
                  <PrivateAssets>all</PrivateAssets>
                </ProjectReference>
              </ItemGroup>
            </Project>
            """;

        // Add must recognize existing non-self-closing reference and not duplicate it
        ProjectReferences.Add(nonSelfClosing, project, referenced).ShouldBe(nonSelfClosing);
        // Remove must delete the full non-self-closing element
        ProjectReferences.Remove(nonSelfClosing, project, referenced).ShouldNotContain("Common.csproj");

        const string commented = """
            <Project Sdk="Microsoft.NET.Sdk">
              <!-- <ProjectReference Include="..\Old\Old.csproj" /> -->
            </Project>
            """;
        var added = ProjectReferences.Add(commented, project, referenced);
        // Must not insert inside the XML comment; creates a real <ItemGroup>
        var doc = System.Xml.Linq.XDocument.Parse(added);
        doc.Descendants("ProjectReference").ShouldHaveSingleItem()
            .Attribute("Include")!.Value.ShouldBe(@"..\Common\Common.csproj");
    }
}
