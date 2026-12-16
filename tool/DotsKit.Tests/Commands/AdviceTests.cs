using DotsKit.Core.Planning;
using DotsKit.Io;
using DotsKit.Solutions;

namespace DotsKit.Tests.Commands;

/// <summary>
/// The known hints of a red check (ADR-010, 2e): a kind of break the template's moves cause is answered with what to do,
/// and a break the set does not know says nothing - a hint is never a guess.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class AdviceTests
{
    private static ProcessResult Build(params string[] lines) => new(1, string.Join('\n', lines), "");

    /// <summary>A conflict marker left in a file the build reads is named, with the way to settle it.</summary>
    [Test]
    public void AConflictMarker_IsNamedWithTheWayOut()
    {
        var advice = Advice.Of(Build("src/services/ST.Demo.Orders/Program.cs(3,1): error CS8300: Merge conflict in file [src/services/ST.Demo.Orders/ST.Demo.Orders.API.csproj]")).ToList();

        advice.ShouldHaveSingleItem().ShouldContain("conflict marker");
        advice[0].ShouldContain("Program.cs");
        advice[0].ShouldContain("merge --abort");
    }

    /// <summary>A project the solution still lists after the template removed it is named, with how to take it out.</summary>
    [Test]
    public void AProjectTheTemplateRemoved_IsNamedWithTheWayOut()
    {
        var advice = Advice.For([new BuildError("/tmp/x/ST.Demo.Old.csproj", "MSB3202", "The project file was not found", "ST.Demo.All")]).ToList();

        advice.ShouldHaveSingleItem().ShouldContain("dotnet sln remove");
    }

    /// <summary>A break no rule covers prints nothing: an unknown error is no place for a hint that might be wrong.</summary>
    [Test]
    public void AnErrorTheSetDoesNotKnow_SaysNothing() =>
        Advice.For([new BuildError("a.cs", "CS9999", "Something the tool has never seen", "ST.Demo.All")]).ShouldBeEmpty();

    /// <summary>A kind of break that repeats many times is said once, naming every file it speaks of.</summary>
    [Test]
    public void AKindOfBreakSaidOnce_NamesEveryFile()
    {
        var advice = Advice.For(
        [
            new BuildError("src/a/A.cs", "CS8300", "Merge conflict in file", "p"),
            new BuildError("src/a/B.cs", "CS8300", "Merge conflict in file", "p"),
        ]).ToList();

        advice.ShouldHaveSingleItem();
        advice[0].ShouldContain("A.cs");
        advice[0].ShouldContain("B.cs");
    }
}
