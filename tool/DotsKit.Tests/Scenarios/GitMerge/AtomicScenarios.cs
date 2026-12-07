using DotsKit.Merging;
using static DotsKit.Tests.Scenarios.GitMerge.GitSolution;

namespace DotsKit.Tests.Scenarios.GitMerge;

/// <summary>
/// A file of the atomic class (ADR-010) is never line-merged: sides that both changed leave the file as one
/// conflict of two whole sides, for a person who takes one of them; a side that did not change against the base
/// is the other side's to take. On the real git, since the routing is written into the attributes the merge is given.
/// </summary>
[TestFixture]
[Category(Sandbox.Category)]
[Parallelizable(ParallelScope.All)]
internal sealed class AtomicScenarios
{
    private const string State = "version.json";
    private const string BaseState = "{ \"version\": \"1.0.0\" }\n";
    private const string TeamsState = "{ \"version\": \"1.0.0\", \"note\": \"the team's\" }\n";
    private const string NextState = "{ \"version\": \"2.0.0\" }\n";
    private const string Plain = "plugins.txt";
    private const string BasePlain = "plugins of 1.0\n";
    private const string NextPlain = "plugins of 2.0\n";

    private static async Task<string> SolutionAsync()
    {
        var root = await GitSolution.SolutionAsync();
        Write(root, State, TeamsState);
        await Git(root, "add", "-A");
        await Git(root, "commit", "-q", "-m", "the team's state file");
        return root;
    }

    private static string Base() => Tree((State, BaseState), (Plain, BasePlain), (Solution, "the template's All.sln\n"));
    private static string Next() => Tree((State, NextState), (Plain, NextPlain), (Solution, "the template's All.sln\n"));

    [Test]
    public async Task AnAtomicFileBothSidesChanged_StandsAsOneConflictOfTwoWholeSides()
    {
        var root = await SolutionAsync();
        var merge = new GitTemplateMerge(Runner, Sandbox.Self);

        var conflicts = await merge.MergeAsync(root, new(Base(), "1.0.0"), new(Next(), "2.0.0"), preferTemplate: false, markBase: false,
            CancellationToken.None, atomic: new HashSet<string> { State });

        conflicts.ShouldContain(State);
        var text = Read(root, State);
        text.ShouldContain("<<<<<<< solution", customMessage: "the file is one conflict, not a line merge");
        text.ShouldContain("the team's", customMessage: "the whole team's side stands in the file");
        text.ShouldContain("\"version\": \"2.0.0\"", customMessage: "the whole template's side stands in the file");
    }

    [Test]
    public async Task AnAtomicFileUnderForce_StillStandsAsOneConflict()
    {
        var root = await SolutionAsync();
        var merge = new GitTemplateMerge(Runner, Sandbox.Self);

        var conflicts = await merge.MergeAsync(root, new(Base(), "1.0.0"), new(Next(), "2.0.0"), preferTemplate: true, markBase: false,
            CancellationToken.None, atomic: new HashSet<string> { State });

        conflicts.ShouldContain(State, "no flag takes an atomic file for the team: the strictest reading holds");
        Read(root, State).ShouldContain("<<<<<<< solution");
    }

    [Test]
    public async Task AnAtomicFileTheTeamDidNotChange_TakesTheTemplatesSideWhole()
    {
        // The solution carries the base's state file as the template 1.0 gave it: the team changed nothing.
        var root = await GitSolution.SolutionAsync();
        Write(root, State, BaseState);
        await Git(root, "add", "-A");
        await Git(root, "commit", "-q", "-m", "the state as the template gave it");
        var merge = new GitTemplateMerge(Runner, Sandbox.Self);

        var conflicts = await merge.MergeAsync(root, new(Base(), "1.0.0"), new(Next(), "2.0.0"), preferTemplate: false, markBase: false,
            CancellationToken.None, atomic: new HashSet<string> { State });

        conflicts.ShouldNotContain(State, "the team changed nothing, so the atomic file takes the template's side whole - no line merge, no conflict");
        Read(root, State).ShouldBe(NextState, "the whole file is the template's, not a line merge of two sides");
    }
}
