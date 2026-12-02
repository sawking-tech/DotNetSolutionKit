using DotsKit.Io;
using DotsKit.Solutions;

namespace DotsKit.Tests.Scenarios;

/// <summary>
/// A type of the template moved to another project and namespace, as 3.0 moves Common's (#101), and the team's code
/// that used it built again by the repair of dotskit upgrade (#117), with the real dotnet build.
/// The scenarios of this folder and what each file checks: README.md beside this file.
/// </summary>
[TestFixture]
[Category(Sandbox.Category)]
[Parallelizable(ParallelScope.All)]
internal sealed class MovedTypeScenarios
{
    private const string Common = "src/common/ST.Demo.Common/ST.Demo.Common.csproj";
    private const string Framework = "src/framework/ST.Demo.Framework.Events/ST.Demo.Framework.Events.csproj";
    private const string Orders = "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/ST.Demo.Orders.Domain.csproj";
    private const string Order = "src/services/ST.Demo.Orders/ST.Demo.Orders.Domain/Order.cs";
    private const string Solution = "src/services/ST.Demo.All.sln";

    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net8.0</TargetFramework>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """;

    private const string EmptySolution = "Microsoft Visual Studio Solution File, Format Version 12.00\nGlobal\nEndGlobal\n";

    private const string EventOf = "namespace {0};\n\npublic sealed class DomainEvent;\n";
    private const string Marker = "namespace ST.Demo.Common;\n\npublic static class Marker;\n";
    private const string OrderText = "using ST.Demo.Common.Events;\n\nnamespace ST.Demo.Orders.Domain;\n\npublic sealed class Order\n{\n    public DomainEvent? Last { get; set; }\n}\n";

    private static readonly ProcessRunner Runner = new();

    private static void Put(string root, string path, string text)
    {
        var full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static string Folder(string project) => Path.GetDirectoryName(project)!;

    [Test]
    public async Task TheIndexOfAGeneratedSolution_FindsATypeOfCommon_InOneHome_WithTheSolutionsNamespace()
    {
        var solution = await Sandbox.SolutionAsync();

        var homes = TypeIndex.Read(solution.Root).Find("IDomainEventHandler");

        homes.ShouldBe([new TypeHome("IDomainEventHandler", $"{Sandbox.Prefix}.Framework.DomainEvents.Handlers",
            $"src/framework/{Sandbox.Prefix}.Framework.DomainEvents/{Sandbox.Prefix}.Framework.DomainEvents.csproj")]);
    }

    [Test]
    public async Task TheTeamsCode_ThatUsesAMovedType_BuildsAfterTheRepair_WithTheUsingAndTheReferenceOfItsNewHome()
    {
        var before = Folders.NewTemp("moved-base");
        Put(before, Common, Project);
        Put(before, Folder(Common) + "/DomainEvent.cs", string.Format(EventOf, "ST.Demo.Common.Events"));
        Put(before, Folder(Common) + "/Marker.cs", Marker);

        // The solution after the merge: the template moved DomainEvent out of Common, the team's Order still uses it.
        var root = Folders.NewTemp("moved-next");
        Put(root, Common, Project);
        Put(root, Folder(Common) + "/Marker.cs", Marker);
        Put(root, Framework, Project);
        Put(root, Folder(Framework) + "/DomainEvent.cs", string.Format(EventOf, "ST.Demo.Framework.Events"));
        Put(root, Orders, Project);
        Put(root, Order, OrderText);
        // Written by hand: dotnet new sln makes an .slnx from the SDK 10 on, and All.sln is an .sln.
        Put(root, Solution, EmptySolution);
        await Runner.RunCheckedAsync("dotnet", ["sln", Solution, "add", Common, Framework, Orders], root, CancellationToken.None);
        await Runner.RunCheckedAsync("dotnet", ["add", Orders, "reference", Common], root, CancellationToken.None);
        var builder = new DotnetBuilder(Runner);
        var failed = await builder.BuildAsync(root, CancellationToken.None);
        failed.Code.ShouldNotBe(0);

        var map = TypeMap.Between(TypeIndex.Read(before), TypeIndex.Read(root));
        var (build, repaired, stopped) = await new ReferenceRepair(new RepairWriter(), builder, new SolutionTypesOnDisk()).RunAsync(root, map, failed, CancellationToken.None);

        build.Code.ShouldBe(0, build.Output + build.Error);
        repaired.ShouldNotBeEmpty();
        stopped.ShouldBeNull();
        File.ReadAllText(Path.Combine(root, Order)).ShouldStartWith("using ST.Demo.Framework.Events;\n");
        File.ReadAllText(Path.Combine(root, Orders)).ShouldContain("ST.Demo.Framework.Events.csproj");
    }

    [Test]
    public async Task TheTeamsCode_ThatUsesAGivenUpNamespace_IsRepairedFromItsText_AndBuildsTheFirstTime()
    {
        var before = Folders.NewTemp("moved-text-base");
        Put(before, Common, Project);
        Put(before, Folder(Common) + "/DomainEvent.cs", string.Format(EventOf, "ST.Demo.Common.Events"));
        Put(before, Folder(Common) + "/Marker.cs", Marker);
        var root = Folders.NewTemp("moved-text-next");
        Put(root, Common, Project);
        Put(root, Folder(Common) + "/Marker.cs", Marker);
        Put(root, Framework, Project);
        Put(root, Folder(Framework) + "/DomainEvent.cs", string.Format(EventOf, "ST.Demo.Framework.Events"));
        Put(root, Orders, Project);
        Put(root, Order, OrderText);
        Put(root, Solution, EmptySolution);
        await Runner.RunCheckedAsync("dotnet", ["sln", Solution, "add", Common, Framework, Orders], root, CancellationToken.None);
        await Runner.RunCheckedAsync("dotnet", ["add", Orders, "reference", Common], root, CancellationToken.None);
        var map = TypeMap.Between(TypeIndex.Read(before), TypeIndex.Read(root));

        var repaired = await new ReferenceRepair(new RepairWriter(), new DotnetBuilder(Runner), new SolutionTypesOnDisk()).BeforeBuildAsync(root, map, [], CancellationToken.None);
        var build = await new DotnetBuilder(Runner).BuildAsync(root, CancellationToken.None);

        repaired.Count.ShouldBe(2);
        build.Code.ShouldBe(0, build.Output + build.Error);
    }

    [Test]
    public async Task TheTeamsCode_ThatNamesAMovedTypeByItsFullName_IsRepairedFromItsText_TheNamespaceItLeftStaying()
    {
        const string shipped = "namespace ST.Demo.Common.Events;\n\npublic sealed class OrderShipped;\n";
        const string fullNames = "namespace ST.Demo.Orders.Domain;\n\npublic sealed class Order\n{\n"
            + "    public ST.Demo.Common.Events.DomainEvent? Last { get; set; }\n"
            + "    public System.Type Kind => typeof(global::ST.Demo.Common.Events.DomainEvent);\n"
            + "    public ST.Demo.Common.Events.OrderShipped? Shipped { get; set; }\n}\n";
        var before = Folders.NewTemp("moved-full-base");
        Put(before, Common, Project);
        Put(before, Folder(Common) + "/DomainEvent.cs", string.Format(EventOf, "ST.Demo.Common.Events"));
        Put(before, Folder(Common) + "/OrderShipped.cs", shipped);
        var root = Folders.NewTemp("moved-full-next");
        Put(root, Common, Project);
        Put(root, Folder(Common) + "/OrderShipped.cs", shipped);
        Put(root, Framework, Project);
        Put(root, Folder(Framework) + "/DomainEvent.cs", string.Format(EventOf, "ST.Demo.Framework.Events"));
        Put(root, Orders, Project);
        Put(root, Order, fullNames);
        Put(root, Solution, EmptySolution);
        await Runner.RunCheckedAsync("dotnet", ["sln", Solution, "add", Common, Framework, Orders], root, CancellationToken.None);
        await Runner.RunCheckedAsync("dotnet", ["add", Orders, "reference", Common], root, CancellationToken.None);
        var map = TypeMap.Between(TypeIndex.Read(before), TypeIndex.Read(root));

        var repaired = await new ReferenceRepair(new RepairWriter(), new DotnetBuilder(Runner), new SolutionTypesOnDisk()).BeforeBuildAsync(root, map, [], CancellationToken.None);
        var build = await new DotnetBuilder(Runner).BuildAsync(root, CancellationToken.None);

        RepairReport.ByProject(repaired).ShouldBe(["  ST.Demo.Orders.Domain: ST.Demo.Common.Events.DomainEvent -> ST.Demo.Framework.Events.DomainEvent; reference to ST.Demo.Framework.Events"]);
        File.ReadAllText(Path.Combine(root, Order)).ShouldContain("typeof(global::ST.Demo.Framework.Events.DomainEvent)");
        File.ReadAllText(Path.Combine(root, Order)).ShouldContain("ST.Demo.Common.Events.OrderShipped?");
        build.Code.ShouldBe(0, build.Output + build.Error);
    }
}
