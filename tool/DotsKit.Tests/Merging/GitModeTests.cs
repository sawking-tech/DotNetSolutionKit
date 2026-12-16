using DotsKit.Io;
using DotsKit.Merging;

namespace DotsKit.Tests.Merging;

/// <summary>The parts of the merge by git that decide: what the template changes between two outputs, and the option.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class GitModeTests
{
    private const string File = "src/a.cs";

    private static FileText Text(string text) => new(text, Bom: false);

    [Test]
    public void TheTemplatesChange_IsAFileAddedRemovedOrChanged_AndAFileItKeptIsNone()
    {
        TemplateDiff.Decide(File, null, Text("a\n"))!.Kind.ShouldBe(ChangeKind.Add);
        TemplateDiff.Decide(File, Text("a\n"), null)!.Kind.ShouldBe(ChangeKind.Delete);
        TemplateDiff.Decide(File, Text("a\n"), Text("b\n"))!.Kind.ShouldBe(ChangeKind.Update);
        TemplateDiff.Decide(File, Text("a\n"), Text("a\r\n")).ShouldBeNull();
    }

    [Test]
    public void AConflictIsMarkedPlain_ByDefault_AndWithItsBaseWhenZdiff3IsNamed()
    {
        Options.Parse("upgrade", ["--yes"]).MarkBase.ShouldBeFalse();
        Options.Parse("upgrade", ["--conflict-style", "zdiff3"]).MarkBase.ShouldBeTrue();
        Options.Parse("upgrade", ["--conflict-style", "plain"]).MarkBase.ShouldBeFalse();
        Should.Throw<ArgumentException>(() => Options.Parse("upgrade", ["--conflict-style", "diff3"])).Message.ShouldContain("name plain or zdiff3");
        Should.Throw<ArgumentException>(() => Options.Parse("init", ["--conflict-style", "zdiff3"])).Message.ShouldContain("init merges nothing");
    }

    [Test]
    public async Task TheFilesGitHidesTheChangesOf_AreNamed_AndNoneOutsideGit()
    {
        var runner = new ProcessRunner();
        var root = Folders.NewTemp("hidden");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "a.json"), "{}");
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "b.json"), "{}");
        var outside = await new Git(runner).HiddenChangesAsync(root, CancellationToken.None);
        await runner.RunCheckedAsync("git", ["init", "-q"], root, CancellationToken.None);
        await runner.RunCheckedAsync("git", ["add", "-A"], root, CancellationToken.None);
        await runner.RunCheckedAsync("git", ["update-index", "--assume-unchanged", "src/a.json"], root, CancellationToken.None);
        // skip-worktree hides local changes the same way, and a merge or a reset writes over them too.
        await runner.RunCheckedAsync("git", ["update-index", "--skip-worktree", "src/b.json"], root, CancellationToken.None);

        var hidden = await new Git(runner).HiddenChangesAsync(root, CancellationToken.None);

        outside.ShouldBeEmpty();
        hidden.ShouldBe(["src/a.json", "src/b.json"], ignoreOrder: true);
    }

    [Test]
    public void AFileNotInUtf8_IsCarriedAsItsBytes_AndARepairLeavesIt()
    {
        var root = Folders.NewTemp("cp1251");
        var file = Path.Combine(root, "Old.cs");
        // "using Old;" and a comment in Windows-1251: bytes no UTF-8 decoder takes.
        byte[] bytes = [.. "using Old;\n// "u8, 0xCF, 0xF0, 0xE8, 0xE2, 0xE5, 0xF2, (byte)'\n'];
        System.IO.File.WriteAllBytes(file, bytes);

        var applied = new DotsKit.Solutions.RepairWriter().ApplyAsync([new DotsKit.Solutions.ReplaceUsing(file, "Old", "New")], CancellationToken.None).Result;

        FileText.Read(root, "Old.cs")!.IsBinary.ShouldBeTrue();
        applied.ShouldBeEmpty();
        System.IO.File.ReadAllBytes(file).ShouldBe(bytes);
    }

    [Test]
    public async Task TheFilesTheSolutionsGitIgnores_AreNamed_AndNoneOutsideGit()
    {
        var runner = new ProcessRunner();
        var root = Folders.NewTemp("ignored");
        Directory.CreateDirectory(Path.Combine(root, "src", "Api"));
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, ".gitignore"), "**/appsettings.Secrets.json\n");
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "Api", "appsettings.Secrets.json"), "{}\n");
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "Api", "appsettings.json"), "{}\n");
        var outsideGit = await new GitIgnoredFiles(runner).InAsync(root, CancellationToken.None);
        await runner.RunCheckedAsync("git", ["init", "-q"], root, CancellationToken.None);

        var ignored = await new GitIgnoredFiles(runner).InAsync(root, CancellationToken.None);

        ignored.ShouldBe(["src/Api/appsettings.Secrets.json"]);
        outsideGit.ShouldBeEmpty();
    }

    [Test]
    public async Task TheFolderOfASolution_InItsRepository_IsNamed_AndTheRootIsNone()
    {
        var runner = new ProcessRunner();
        var root = Folders.NewTemp("prefix");
        Directory.CreateDirectory(Path.Combine(root, "backend"));
        await runner.RunCheckedAsync("git", ["init", "-q"], root, CancellationToken.None);

        (await new Git(runner).PrefixAsync(Path.Combine(root, "backend"), CancellationToken.None)).ShouldBe("backend/");
        (await new Git(runner).PrefixAsync(root, CancellationToken.None)).ShouldBeEmpty();
    }

    [Test]
    public async Task UncommittedChanges_AreCommittedBesideTheRun_AndPutBackUncommitted()
    {
        var runner = new ProcessRunner();
        var root = Folders.NewTemp("uncommitted");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "a.cs"), "a\n");
        await runner.RunCheckedAsync("git", ["init", "-q"], root, CancellationToken.None);
        await runner.RunCheckedAsync("git", ["add", "-A"], root, CancellationToken.None);
        await runner.RunCheckedAsync("git", ["commit", "-q", "-m", "base"], root, CancellationToken.None);
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "a.cs"), "a\ndirty\n");
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "new.cs"), "new\n");
        var git = new Git(runner);

        var taken = await git.CommitUncommittedAsync(root, "dotskit: uncommitted changes, taken into the upgrade", CancellationToken.None);

        taken.ShouldNotBeNull();
        (await git.IsCleanAsync(root, CancellationToken.None)).ShouldBeTrue();
        (await runner.RunCheckedAsync("git", ["log", "-1", "--format=%s"], root, CancellationToken.None)).Trim()
            .ShouldBe("dotskit: uncommitted changes, taken into the upgrade");
        (await runner.RunCheckedAsync("git", ["show", "--format=", "--name-only", "HEAD"], root, CancellationToken.None)).ShouldContain("src/new.cs");

        await git.UncommitAsync(root, taken.Value.Previous, CancellationToken.None);

        (await git.IsCleanAsync(root, CancellationToken.None)).ShouldBeFalse();
        (await System.IO.File.ReadAllTextAsync(Path.Combine(root, "src", "a.cs"))).ShouldContain("dirty");
        (await runner.RunCheckedAsync("git", ["status", "--porcelain"], root, CancellationToken.None)).ShouldContain("?? src/new.cs");
    }

    [Test]
    public async Task UncommittedChanges_WithoutGitIdentity_AreCommittedAsDotskit()
    {
        var runner = new WithoutGitIdentity(new ProcessRunner());
        var root = Folders.NewTemp("uncommitted-no-identity");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "a.cs"), "a\n");
        await runner.RunCheckedAsync("git", ["init", "-q"], root, CancellationToken.None);
        await runner.RunCheckedAsync("git", ["add", "-A"], root, CancellationToken.None);
        // The team's commit carries its identity for one command only, the way generate.sh commits: git still
        // knows no committer, as on a fresh runner.
        await runner.RunCheckedAsync("git", ["-c", "user.name=team", "-c", "user.email=team@example.com", "commit", "-q", "-m", "base"], root, CancellationToken.None);
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "a.cs"), "a\ndirty\n");

        var taken = await new Git(runner).CommitUncommittedAsync(root, "dotskit: uncommitted changes, taken into the upgrade", CancellationToken.None);

        taken.ShouldNotBeNull();
        (await runner.RunCheckedAsync("git", ["log", "-1", "--format=%an"], root, CancellationToken.None)).Trim()
            .ShouldBe(Git.FallbackUserName);
    }

    [Test]
    public async Task UncommittedChanges_WithHalfOfGitIdentity_KeepTheConfiguredHalf()
    {
        var runner = new WithoutGitIdentity(new ProcessRunner());
        var root = Folders.NewTemp("uncommitted-half-identity");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "a.cs"), "a\n");
        await runner.RunCheckedAsync("git", ["init", "-q"], root, CancellationToken.None);
        await runner.RunCheckedAsync("git", ["add", "-A"], root, CancellationToken.None);
        await runner.RunCheckedAsync("git", ["-c", "user.name=team", "-c", "user.email=team@example.com", "commit", "-q", "-m", "base"], root, CancellationToken.None);
        // The team configures a name only; a blank value counts as none, the same as a missing one.
        await runner.RunCheckedAsync("git", ["config", "user.name", "team"], root, CancellationToken.None);
        await runner.RunCheckedAsync("git", ["config", "user.email", ""], root, CancellationToken.None);
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "a.cs"), "a\ndirty\n");

        await new Git(runner).CommitUncommittedAsync(root, "dotskit: uncommitted changes, taken into the upgrade", CancellationToken.None);

        var author = await runner.RunCheckedAsync("git", ["log", "-1", "--format=%an %ae"], root, CancellationToken.None);
        // The configured name stays; only the missing half falls back to the tool.
        author.Trim().ShouldBe($"team {Git.FallbackUserEmail}");
    }

    /// <summary>A merge by git that merges nothing and names the files of the next output it left off the branch.</summary>
    private sealed class LeavingOut(params string[] leftOut) : IGitMerge
    {
        public IReadOnlySet<string> LeftOut { get; } = leftOut.ToHashSet();

        public IReadOnlyList<string> Taken => [];

        public Task<IReadOnlyList<string>> MergeAsync(string root, TemplateCommit @base, TemplateCommit next, bool preferTemplate, bool markBase, CancellationToken ct,
            IReadOnlySet<string>? protectedFromForce = null, IReadOnlySet<string>? writtenByTheTool = null, IReadOnlySet<string>? atomic = null) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task StageAsync(string root, IReadOnlyList<string> paths, CancellationToken ct, bool force = false) => Task.CompletedTask;

        public Task AbortAsync(string root, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class NoBuild : DotsKit.Solutions.IBuilder
    {
        public Task<ProcessResult> BuildAsync(string root, CancellationToken ct) => Task.FromResult(new ProcessResult(0, "", ""));
    }

    [Test]
    public async Task AFileTheBranchLeftOut_IsWrittenBesideTheMerge_AndANewFileGitPutElsewhereIsNot()
    {
        const string secrets = "src/services/Stock/Stock.API/appsettings.Secrets.json";
        const string moved = "src/services/Stock/Stock.API/New.cs";
        var root = Folders.NewTemp("left-out");
        Directory.CreateDirectory(Path.Combine(root, "src", "services"));
        await System.IO.File.WriteAllTextAsync(Path.Combine(root, "src", "services", "ST.Demo.All.sln"), "");
        var manifest = new Manifest { Template = "2.9.0", Solution = ["--NamespaceRoot", "ST", "--ProductName", "Demo"], Services = [] };
        Change[] added = [new(secrets, ChangeKind.Add, Text("{}\n"), "new in the template"), new(moved, ChangeKind.Add, Text("class New;\n"), "new in the template")];
        var plan = new DotsKit.Core.Planning.Plan(root, manifest, added, DotsKit.Solutions.MembershipChange.None, ByGit: (new TemplateCommit("base", "2.8.0"), new TemplateCommit("next", "2.9.0")));
        var writer = new DotsKit.Core.Planning.PlanWriter(new DotsKit.Solutions.SolutionProjects(new ProcessRunner()), new LeavingOut(secrets),
            new DotsKit.Solutions.ReferenceRepair(new DotsKit.Solutions.RepairWriter(), new NoBuild(), new DotsKit.Solutions.SolutionTypesOnDisk()));

        await writer.WriteAsync(plan, mergeStands: false, CancellationToken.None);

        System.IO.File.Exists(Path.Combine(root, secrets)).ShouldBeTrue();
        System.IO.File.Exists(Path.Combine(root, moved)).ShouldBeFalse();
    }
}
