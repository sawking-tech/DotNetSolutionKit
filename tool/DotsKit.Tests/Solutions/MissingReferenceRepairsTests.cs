using DotsKit.Solutions;

namespace DotsKit.Tests.Solutions;

/// <summary>
/// The missing-reference repair (ADR-010, the inferred compensation): a type the build cannot see although nothing
/// moved - the solution lost its transitive sight of the type - gets its project referenced and the using added, the
/// home taken from the index of the solution's own types. A name with two homes and a reference that would close a
/// cycle are not offered: those are a person's to settle.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class MissingReferenceRepairsTests
{
    private const string CommonRelative = "src/common/ST.Demo.Common/ST.Demo.Common.csproj";
    private const string ContractsRelative = "src/common/ST.Demo.Common.Contracts/ST.Demo.Common.Contracts.csproj";
    private const string OrdersRelative = "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.csproj";
    private const string OrderFileRelative = "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs";
    private const string MoneyFileRelative = "src/common/ST.Demo.Common/Money.cs";

    /// <summary>The solution's root as the code builds it: a full path, whatever the machine's separator. Nothing is
    /// read here, so the folder need not exist - the strategy works on strings alone.</summary>
    private static readonly string Root = Path.GetFullPath("st-nothing-moved");

    private static readonly string CommonProject = Rooted(CommonRelative);
    private static readonly string ContractsProject = Rooted(ContractsRelative);
    private static readonly string OrdersProject = Rooted(OrdersRelative);
    private static readonly string OrderFile = Rooted(OrderFileRelative);
    private static readonly string MoneyFile = Rooted(MoneyFileRelative);

    /// <summary>A path as the code makes it: the root joined and made full, so a fixture written on one machine holds
    /// on another.</summary>
    private static string Rooted(string relative) => Path.GetFullPath(Path.Combine(Root, relative));

    /// <summary>The solution's own types: the unit of work in Common, the money type in Common.Contracts. The index
    /// keys by the path relative to the root, the one form the strategy reads.</summary>
    private static readonly TypeIndex Index = TypeIndex.Of([
        (CommonRelative, "namespace ST.Demo.Common;\n\npublic interface IUnitOfWork;\n"),
        (ContractsRelative, "namespace ST.Demo.Common.Contracts;\n\npublic sealed record Money(decimal Amount);\n"),
    ]);

    private static BuildError Error(string code, string message) => new(OrderFile, code, message, OrdersProject);

    private static TypeMap EmptyMap() => new([], new HashSet<string>(StringComparer.Ordinal));

    private static Dictionary<string, IReadOnlySet<string>> Graph(params (string From, string To)[] edges) =>
        edges.GroupBy(e => e.From, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (IReadOnlySet<string>)g.Select(e => e.To).ToHashSet(StringComparer.Ordinal));

    // The exact sentences Roslyn prints, taken from a real build in each locale: English quotes a name with a single
    // mark, Russian with a double one. A test that writes its own quoting proves nothing about the compiler's.
    private static string MissingTypeInRussian(string name) => $"Не удалось найти тип или имя пространства имен \"{name}\" (возможно, отсутствует директива using или ссылка на сборку).";

    private static string MissingTypeInEnglish(string name) => $"The type or namespace name '{name}' could not be found (are you missing a using directive or an assembly reference?)";

    private static string MissingNamespaceInRussian(string missing, string lookedIn) => $"Тип или имя пространства имен \"{missing}\" не существует в пространстве имен \"{lookedIn}\" (возможно, отсутствует ссылка на сборку).";

    private static string MissingNamespaceInEnglish(string missing, string lookedIn) => $"The type or namespace name '{missing}' does not exist in the namespace '{lookedIn}' (are you missing an assembly reference?)";

    [Test]
    public void TheMessageMayComeInAnyLocale_TheNameIsTakenFromTheQuotesEitherWay()
    {
        List<BuildError> russian = [Error("CS0246", MissingTypeInRussian("IUnitOfWork"))];
        List<BuildError> english = [Error("CS0246", MissingTypeInEnglish("IUnitOfWork"))];

        var fromRussian = MissingReferenceRepairs.Of(russian, EmptyMap(), Index, Graph(), Root);
        var fromEnglish = MissingReferenceRepairs.Of(english, EmptyMap(), Index, Graph(), Root);

        fromEnglish.ShouldBe(fromRussian);
        fromEnglish.ShouldNotBeEmpty();
    }

    [Test]
    public void TheNamespaceMessageOfEitherLocale_IsReadTheSameWay()
    {
        List<BuildError> russian = [Error("CS0234", MissingNamespaceInRussian("Contracts", "ST.Demo.Common"))];
        List<BuildError> english = [Error("CS0234", MissingNamespaceInEnglish("Contracts", "ST.Demo.Common"))];

        var fromRussian = MissingReferenceRepairs.Of(russian, EmptyMap(), Index, Graph(), Root);
        var fromEnglish = MissingReferenceRepairs.Of(english, EmptyMap(), Index, Graph(), Root);

        fromEnglish.ShouldBe(fromRussian);
    }

    [TestCase("The type or namespace name 'IUnitOfWork' could not be found (are you missing a using directive or an assembly reference?)")]
    [TestCase("Не удалось найти тип или имя пространства имен \"IUnitOfWork\" (возможно, отсутствует директива using или ссылка на сборку).")]
    public void TheRealSentenceOfEitherLocale_NamesTheMissingType(string message)
    {
        List<BuildError> errors = [Error("CS0246", message)];

        var repairs = MissingReferenceRepairs.Of(errors, EmptyMap(), Index, Graph(), Root);

        repairs.ShouldNotBeEmpty("the type is in the index, and the sentence names it in either quoting");
    }

    [Test]
    public void ATypeNoMoveExplains_GetsItsProjectReferenced_AndItsUsingAdded()
    {
        List<BuildError> errors = [Error("CS0246", MissingTypeInRussian("IUnitOfWork"))];

        var repairs = MissingReferenceRepairs.Of(errors, EmptyMap(), Index, Graph(), Root);

        List<Repair> expected = [new AddReference(OrdersProject, CommonProject), new AddUsing(OrderFile, "ST.Demo.Common")];
        repairs.ShouldBe(expected, ignoreOrder: false);
    }

    [Test]
    public void ANamespaceTheBuildCannotSee_IsAnsweredByTheHomeOfTheTypesItHolds()
    {
        List<BuildError> errors = [Error("CS0234", "Тип или имя пространства имен \"Contracts\" не существует в пространстве имен \"ST.Demo.Common\" (возможно, отсутствует ссылка на сборку).")];

        List<Repair> expected = [new AddReference(OrdersProject, ContractsProject), new AddUsing(OrderFile, "ST.Demo.Common.Contracts")];
        MissingReferenceRepairs.Of(errors, EmptyMap(), Index, Graph(), Root).ShouldBe(expected);
    }

    [Test]
    public void ANameTheTemplateMoved_IsLeftToTheMovedTypeStrategy_NotThisOne()
    {
        var index = TypeIndex.Of([("src/common/ST.Demo.Common.Events/ST.Demo.Common.Events.csproj", "namespace ST.Demo.Common.Events;\n\npublic sealed class DomainEvent;\n")]);
        var map = new TypeMap([new TypeMove(new TypeHome("DomainEvent", "ST.Demo.Common.Events", "src/common/ST.Demo.Common.Events/ST.Demo.Common.Events.csproj"), new TypeHome("DomainEvent", "ST.Demo.Framework.Events", "src/framework/ST.Demo.Framework.Events/ST.Demo.Framework.Events.csproj"))],
            new HashSet<string>(StringComparer.Ordinal));
        List<BuildError> errors = [Error("CS0246", MissingTypeInRussian("DomainEvent"))];

        MissingReferenceRepairs.Of(errors, map, index, Graph(), Root).ShouldBeEmpty();
    }

    [Test]
    public void ANameWithTwoHomes_IsNotOffered_APersonSettlesIt()
    {
        var index = TypeIndex.Of([
            ("src/common/ST.Demo.Common/ST.Demo.Common.csproj", "namespace ST.Demo.Common;\n\npublic interface IUnitOfWork;\n"),
            ("src/common/ST.Demo.Common.Contracts/ST.Demo.Common.Contracts.csproj", "namespace ST.Demo.Common.Contracts;\n\npublic interface IUnitOfWork;\n"),
        ]);
        List<BuildError> errors = [Error("CS0246", MissingTypeInRussian("IUnitOfWork"))];

        MissingReferenceRepairs.Of(errors, EmptyMap(), index, Graph(), Root).ShouldBeEmpty();
    }

    [Test]
    public void AReferenceThatWouldCloseACycle_IsNotOffered()
    {
        // Contracts references Common; a repair of a Common project by Contracts would close that cycle. The error
        // sits in the Common project itself, so the home it asks for is Contracts - the edge the graph has reversed.
        var graph = Graph(("src/common/ST.Demo.Common.Contracts/ST.Demo.Common.Contracts.csproj", "src/common/ST.Demo.Common/ST.Demo.Common.csproj"));
        List<BuildError> errors = [new BuildError(MoneyFile, "CS0246", MissingTypeInRussian("Money"), CommonProject)];

        MissingReferenceRepairs.Of(errors, EmptyMap(), Index, graph, Root).ShouldBeEmpty();
    }

    [Test]
    public void ANameNoProjectOfTheSolutionDeclares_IsNotOffered_APackageTypeSaysNothingTheIndexAnswers()
    {
        List<BuildError> errors = [Error("CS0246", MissingTypeInRussian("JsonSerializer"))];

        MissingReferenceRepairs.Of(errors, EmptyMap(), Index, Graph(), Root).ShouldBeEmpty();
    }

    [Test]
    public void ATypeTheTemplateDeleted_IsAdvisedWithTheTwoWaysOut_OneLinePerName()
    {
        // IRepositoryBase is the template's: the base had it, the next has none, and the build misses it.
        var map = TypeMap.Between(
            TypeIndex.Of([("src/common/ST.Demo.Common/ST.Demo.Common.csproj", "namespace ST.Demo.Common.Domain.Persistence;\n\npublic interface IRepositoryBase;\n")]),
            TypeIndex.Of([("src/common/ST.Demo.Common/ST.Demo.Common.csproj", "namespace ST.Demo.Common.Domain.Persistence;\n\npublic interface ISpecificationRepository;\n")]));
        List<BuildError> errors =
        [
            Error("CS0246", MissingTypeInRussian("IRepositoryBase")),
            Error("CS0246", MissingTypeInRussian("IRepositoryBase")),
            Error("CS0103", MissingTypeInRussian("IRepositoryBase")),
        ];

        var advice = MissingReferenceRepairs.Advise(errors, map);

        advice.Count.ShouldBe(1);
        advice[0].ShouldStartWith("the template deleted IRepositoryBase");
        advice[0].ShouldContain("compatibility copy");
        advice[0].ShouldContain("template's replacement");

        // A name the template kept is no deletion, and asks no advice.
        var kept = TypeMap.Between(
            TypeIndex.Of([("src/common/ST.Demo.Common/ST.Demo.Common.csproj", "namespace ST.Demo.Common;\n\npublic interface IUnitOfWork;\n")]),
            TypeIndex.Of([("src/common/ST.Demo.Common/ST.Demo.Common.csproj", "namespace ST.Demo.Common;\n\npublic interface IUnitOfWork;\n")]));
        List<BuildError> unit = [Error("CS0246", MissingTypeInRussian("IUnitOfWork"))];

        MissingReferenceRepairs.Advise(unit, kept).ShouldBeEmpty();
    }

    [Test]
    public void ANamespaceTheTemplateGaveUp_IsAdvisedWithTheTwoWaysOut_OneLinePerNamespace()
    {
        // Contracts.Shared is the base's namespace the next output declares not; the solution's own types keep it.
        var map = TypeMap.Between(
            TypeIndex.Of([("src/common/ST.Demo.Common.Contracts/ST.Demo.Common.Contracts.csproj", "namespace ST.Demo.Common.Contracts.Shared;\n\npublic enum PartnerType;\n")]),
            TypeIndex.Of([("src/common/ST.Demo.Common.Contracts/ST.Demo.Common.Contracts.csproj", "namespace ST.Demo.Common.Contracts;\n\npublic enum PartnerKind;\n")]));
        List<BuildError> errors =
        [
            new BuildError(MoneyFile, "CS0234", MissingNamespaceInRussian("Shared", "ST.Demo.Common.Contracts"), CommonProject),
            new BuildError(MoneyFile, "CS0234", MissingNamespaceInRussian("Shared", "ST.Demo.Common.Contracts"), CommonProject),
        ];

        var advice = MissingReferenceRepairs.Advise(errors, map);

        advice.Count.ShouldBe(1);
        advice[0].ShouldStartWith("the template gave up namespace ST.Demo.Common.Contracts.Shared");
        advice[0].ShouldContain("move them beside the solution's own domain code");
        advice[0].ShouldContain("keep the namespace declared");
    }

    [Test]
    public void ANamespaceWithMultiplePublicTypesInOneProject_StillRepairsCs0234()
    {
        var multiTypeIndex = TypeIndex.Of([
            (ContractsProject, "namespace ST.Demo.Common.Contracts;\n\npublic sealed record OrderCreated;\npublic sealed record OrderCancelled;\n"),
        ]);
        List<BuildError> errors = [Error("CS0234", MissingNamespaceInEnglish("Contracts", "ST.Demo.Common"))];

        var repairs = MissingReferenceRepairs.Of(errors, EmptyMap(), multiTypeIndex, Graph(), Root);

        repairs.ShouldBe([new AddReference(OrdersProject, ContractsProject), new AddUsing(OrderFile, "ST.Demo.Common.Contracts")]);
    }

    [TestCase("public static T AddFeature<T>(this IServiceCollection services) => default!;", "AddFeature")]
    [TestCase("public static async Task FlushAsync(this IUnitOfWork uow) => await Task.CompletedTask;", "FlushAsync")]
    [TestCase("public static Dictionary<string, int> ParseMap(this string text) => new();", "ParseMap")]
    public void TypeIndex_IndexesGenericAsyncAndSpacedReturnExtensionMethods(string declaration, string expectedName)
    {
        var index = TypeIndex.Of([(CommonProject, $"namespace ST.Demo.Common;\npublic static class Ext {{\n    {declaration}\n}}\n")]);

        index.Find(expectedName).ShouldHaveSingleItem();
    }

    [TestCase("C:\\repo\\Order.cs(12,5): error CS0246: The type 'Foo' could not be found [C:\\repo\\Orders.csproj]", "C:\\repo\\Order.cs")]
    [TestCase("C:\\repo\\Order.cs(12,5,12,20): error CS0246: The type 'Foo' could not be found [C:\\repo\\Orders.csproj]", "C:\\repo\\Order.cs")]
    public void BuildErrors_Parse_StripsTwoAndFourNumberSpansFromFilePath(string line, string expectedFile)
    {
        var parsed = BuildErrors.Parse(line);

        parsed.ShouldHaveSingleItem();
        parsed[0].File.ShouldBe(expectedFile);
        parsed[0].Code.ShouldBe("CS0246");
    }
}
