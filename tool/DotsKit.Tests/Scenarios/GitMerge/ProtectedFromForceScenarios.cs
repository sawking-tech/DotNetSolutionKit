using DotsKit.Merging;
using static DotsKit.Tests.Scenarios.GitMerge.GitSolution;

namespace DotsKit.Tests.Scenarios.GitMerge;

/// <summary>
/// --force stops at a file whose registry entry forbids it (ADR-010): the merge keeps the conflict of that file however
/// the flag was passed, and takes the template's side in the others, as it always did. On the real git, since the rule
/// is written into the attributes the merge is given and git is what applies it.
/// The scenarios of this folder and what each file checks: README.md beside this file.
/// </summary>
[TestFixture]
[Category(Sandbox.Category)]
[Parallelizable(ParallelScope.All)]
internal sealed class ProtectedFromForceScenarios
{
    private const string Props = "Directory.Build.props";
    private const string BaseProps = "treat warnings as errors\n";
    private const string TeamsProps = "treat warnings as errors\nthe team's property\n";
    private const string NextProps = "treat warnings as errors\nthe template's property\n";
    private const string BasePlugins = "plugins of 1.0\n";
    private const string NextPlugins = "plugins of 2.0\n";

    private static async Task<string> SolutionAsync()
    {
        var root = await GitSolution.SolutionAsync();
        Write(root, Props, TeamsProps);
        Write(root, ProgramFile, TeamsProgram);
        await Git(root, "add", "-A");
        await Git(root, "commit", "-q", "-m", "the team's build props and plugin file");
        return root;
    }

    private static string Base() =>
        Tree((Props, BaseProps), (ProgramFile, BaseProgram), (Solution, "the template's All.sln\n"), ("plugins.txt", BasePlugins));

    private static string Next() =>
        Tree((Props, NextProps), (ProgramFile, NextProgram), (Solution, "the template's All.sln\n"), ("plugins.txt", NextPlugins));

    [Test]
    public async Task UnderForce_TheProtectedFileKeepsItsConflict_AndTheOtherTakesTheTemplatesSide()
    {
        var root = await SolutionAsync();
        var merge = new GitTemplateMerge(Runner, Sandbox.Self);

        var conflicts = await merge.MergeAsync(root, new(Base(), "1.0.0"), new(Next(), "2.0.0"), preferTemplate: true, markBase: false,
            CancellationToken.None, protectedFromForce: new HashSet<string> { Props });

        conflicts.ShouldBe([Props], "the protected file keeps its conflict; the plugin file's conflict took the template's side");
        Read(root, Props).ShouldContain("the team's property", customMessage: "the team's text stands, and the template's line is left for the person to take");
        Read(root, "plugins.txt").ShouldBe(NextPlugins, "a file the registry does not protect follows --force as before");
        merge.Taken.ShouldNotContain(Props);
        merge.Taken.ShouldContain("plugins.txt");
    }

    [Test]
    public async Task WithoutTheRegistry_ForceTakesTheProtectedFileWhole_AsBefore()
    {
        var root = await SolutionAsync();
        var merge = new GitTemplateMerge(Runner, Sandbox.Self);

        var conflicts = await merge.MergeAsync(root, new(Base(), "1.0.0"), new(Next(), "2.0.0"), preferTemplate: true, markBase: false, CancellationToken.None);

        conflicts.ShouldBeEmpty();
        Read(root, Props).ShouldBe(NextProps, "a tool that reads no registry merges as the version before it did");
    }

    [Test]
    public async Task AProtectedFileTheTeamRemoved_KeepsItsConflictUnderForce()
    {
        var root = await SolutionAsync();
        File.Delete(Path.Combine(root, Props));
        await Git(root, "add", "-A");
        await Git(root, "commit", "-q", "-m", "the team removed the build props");
        var merge = new GitTemplateMerge(Runner, Sandbox.Self);

        var conflicts = await merge.MergeAsync(root, new(Base(), "1.0.0"), new(Next(), "2.0.0"), preferTemplate: true, markBase: false,
            CancellationToken.None, protectedFromForce: new HashSet<string> { Props });

        conflicts.ShouldContain(Props, "the template changed a file the team removed: --force puts it back for any other file, and the registry keeps the conflict for this one");
        File.Exists(Path.Combine(root, Props)).ShouldBeTrue("git leaves the template's side in the tree beside the conflict, so a person sees what lies at stake");
        merge.Taken.ShouldNotContain(Props, "the file is not among those --force settled, since no side was taken for it");
    }

    /// <summary>
    /// The repair that takes the template's side where the team changed nothing but using lines runs on an ordinary file
    /// and stops at a protected one, whose conflict stays for a person: the registry's word on --force covers every way
    /// the merge settles a file on the template's side, not only -X theirs.
    /// </summary>
    [Test]
    public async Task AProtectedFile_IsNoFileTheRepairTakesTheTemplatesSideIn()
    {
        const string file = "src/services/ST.Demo.Orders/Setup.cs";
        var root = await SolutionAsync();
        Write(root, file, "using A;\nusing B;\n\nclass Setup { }\n");
        await Git(root, "add", "-A");
        await Git(root, "commit", "-q", "-m", "the team's usings");
        var merge = new GitTemplateMerge(Runner, Sandbox.Self);
        var baseTree = Tree((file, "using A;\n\nclass Setup { }\n"));
        var nextTree = Tree((file, "using A;\nusing C;\n\nclass Setup { }\n"));

        var conflicts = await merge.MergeAsync(root, new(baseTree, "1.0.0"), new(nextTree, "2.0.0"), preferTemplate: true, markBase: false,
            CancellationToken.None, protectedFromForce: new HashSet<string> { file });

        conflicts.ShouldContain(file, "the file's own change is using lines only, which the repair would settle for the template; the registry keeps the conflict");
    }
}
