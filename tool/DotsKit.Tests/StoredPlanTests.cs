using DotsKit.Io;
using DotsKit.Planning;

namespace DotsKit.Tests;

/// <summary>
/// The plan written beside the manifest (ADR-010): the same nodes come back from the file, a file of a shape the tool
/// does not know is refused rather than guessed at, and a broken file names itself with a way out.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class StoredPlanTests
{
    private const string Service = "src/services/ST.Demo.Orders";
    private const string Domain = Service + "/ST.Demo.Orders.Domain/Order.cs";

    /// <summary>A temp root with a .git/HEAD naming the branch: the plan's file belongs to a branch, so the tests give it one.</summary>
    private static string Root(string branch = "main")
    {
        var root = Folders.NewTemp("plan");
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/" + branch);
        return root;
    }

    private static string Path0(string root)
    {
        var path = StoredPlan.PlanPathOf(root)!;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    /// <summary>The plan a run derives, and the plan a later run reads, are the same nodes in the same order.</summary>
    [Test]
    public void APlanWrittenToTheFile_ComesBackTheSame()
    {
        var root = Root();
        IReadOnlyList<PlanNode> nodes =
        [
            new("shared", ["Directory.Packages.props"], []),
            new("orders", [], [new("orders-domain", [Domain], [])]),
        ];

        StoredPlan.Of(nodes, "3.0.0").Write(root);

        var read = StoredPlan.Load(root);
        read.ShouldNotBeNull();
        read.To.ShouldBe("3.0.0");
        read.ToNodes().Select(n => n.Name).ShouldBe(nodes.Select(n => n.Name));
        read.ToNodes()[1].Children.Single().Paths.ShouldBe([Domain]);
    }

    /// <summary>A gate survives the round trip: the node that closes with a check stays that in the file.</summary>
    [Test]
    public void AGate_SurvivesTheFile()
    {
        var root = Root();

        StoredPlan.Of([new("shared", ["Directory.Packages.props"], []) { Gate = true }], "3.0.0").Write(root);

        StoredPlan.Load(root)!.ToNodes().Single().Gate.ShouldBeTrue();
    }

    /// <summary>A file of a shape this tool does not know is refused with both numbers and a way out, not read by guesswork.</summary>
    [Test]
    public void AFileOfAnotherShape_IsRefusedByName()
    {
        var root = Root();
        File.WriteAllText(Path0(root), """{"schemaVersion":2,"to":"4.0.0","nodes":[]}""");

        var error = Should.Throw<InvalidOperationException>(() => StoredPlan.Load(root));
        error.Message.ShouldContain("shape 2");
        error.Message.ShouldContain("shape 1");
    }

    /// <summary>The file belongs to the upgrade: once it finishes, the next run derives its own plan instead of reading a stale one.</summary>
    [Test]
    public void ARemovedFile_ReadsAsNoPlan()
    {
        var root = Root();
        StoredPlan.Of([new("shared", [], [])], "3.0.0").Write(root);

        StoredPlan.Remove(root);

        StoredPlan.Load(root).ShouldBeNull();
        StoredPlan.Remove(root);
    }

    /// <summary>The state of a run is one name in the file, not a number a reordering would move.</summary>
    [Test]
    public void TheStateOfARun_IsItsNameInTheFile()
    {
        var root = Root();
        StoredPlan.Of([new("shared", [], [])], "3.0.0").At(RunState.PausedOnGate, "shared").Write(root);

        var text = File.ReadAllText(Path0(root));
        text.ShouldContain("\"state\": \"PausedOnGate\"");
        StoredPlan.Load(root)!.State.ShouldBe(RunState.PausedOnGate);
        StoredPlan.Load(root)!.Node.ShouldBe("shared");
    }

    /// <summary>A manifest of a run that stopped before the states existed reads its flags into one state, not two.</summary>
    [Test]
    public void TheFlagsOfAnOlderRun_ReadIntoOneState()
    {
        IReadOnlyList<PlanNode> nodes = [new("shared", [], [])];

        StoredPlan.Migrated(nodes, "3.0.0", pausedOnGate: "shared", inConflict: null).State.ShouldBe(RunState.PausedOnGate);
        StoredPlan.Migrated(nodes, "3.0.0", pausedOnGate: null, inConflict: "a.cs").State.ShouldBe(RunState.Conflicted);
        StoredPlan.Migrated(nodes, "3.0.0", pausedOnGate: null, inConflict: null).State.ShouldBe(RunState.Merging);
    }

    /// <summary>A state a run never reached is no shape of this file: an unknown name is refused with the list, not guessed.</summary>
    [Test]
    public void AnUnknownState_IsRefusedWithTheList()
    {
        var root = Root();
        File.WriteAllText(Path0(root),
            """{"schemaVersion":1,"to":"3.0.0","nodes":[],"state":"Sleeping"}""");

        var error = Should.Throw<InvalidOperationException>(() => StoredPlan.Load(root));
        error.Message.ShouldContain("Sleeping");
    }

    /// <summary>The file's name carries the branch, slugged, with four hex of its hash - the tournament's name of 29.11.</summary>
    [Test]
    public void TheFileIsNamedByTheBranch_SlugAndHash()
    {
        var root = Root("chore/dotskit-rehearsal");

        var path = StoredPlan.PlanPathOf(root)!;

        Path.GetFileName(Path.GetDirectoryName(path)).ShouldBe("plans");
        Path.GetFileName(path).ShouldMatch(@"^chore-dotskit-rehearsal\.[0-9a-f]{4}\.json$");
    }

    /// <summary>The write keeps the tree clean: the plans' folder goes into .git/info/exclude, not into a committed file.</summary>
    [Test]
    public void TheWrite_ExcludesThePlansFolder_InTheRepositorysOwnExclude()
    {
        var root = Root();

        StoredPlan.Of([new("shared", [], [])], "3.0.0").Write(root);

        File.ReadAllLines(Path.Combine(root, ".git", "info", "exclude")).ShouldContain(".dotskit/plans/");
        StoredPlan.Of([new("shared", [], [])], "3.0.0").Write(root);
        File.ReadAllLines(Path.Combine(root, ".git", "info", "exclude")).Count(l => l == ".dotskit/plans/").ShouldBe(1, "written once, however many runs");
    }

    /// <summary>A plan signed by another branch is no plan of this run: it is ignored, never read as this branch's own.</summary>
    [Test]
    public void APlanOfAnotherBranch_IsNotRead()
    {
        var root = Root("feature/a");
        StoredPlan.Of([new("shared", [], [])], "3.0.0").Write(root);
        // The same file, but HEAD moved to another branch: the address no longer matches, and neither would the signature.
        File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/feature/b" + "\n");

        StoredPlan.Load(root).ShouldBeNull();
    }

    /// <summary>A detached HEAD has no branch, so no plan file: the run derives its plan every time.</summary>
    [Test]
    public void ADetachedHead_HasNoPlanFile()
    {
        var root = Folders.NewTemp("plan");
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "0123456789abcdef0123456789abcdef01234567");

        StoredPlan.PlanPathOf(root).ShouldBeNull();
        StoredPlan.Of([new("shared", [], [])], "3.0.0").Write(root);
        StoredPlan.Load(root).ShouldBeNull();
    }

    /// <summary>The file is UTF-8 with LF on every OS and ends with one line end, so a diff of it stays readable.</summary>
    [Test]
    public void TheFile_IsLfAndEndsWithOneLineEnd()
    {
        var text = StoredPlan.Of([new("shared", ["a/b.cs"], [])], "3.0.0").Serialize();

        text.ShouldNotContain("\r\n");
        text.ShouldEndWith("\n");
        text.ShouldNotEndWith("\n\n");
        text.ShouldContain("_comment_schemaVersion");
    }
}
