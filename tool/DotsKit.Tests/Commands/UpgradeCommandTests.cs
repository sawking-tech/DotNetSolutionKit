using DotsKit.Commands;
using DotsKit.Generation;
using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Core.Planning;
using DotsKit.Solutions;
using DotsKit.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace DotsKit.Tests.Commands;

/// <summary>What dotskit upgrade refuses before it plans anything, and the plan it asks for: no template, no processes.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class UpgradeCommandTests
{
    private const string ToolVersion = "2.8.0";

    private sealed class Fakes
    {
        public bool Clean { get; init; } = true;

        /// <summary>The commit git names for a clean tree, call by call; null for a tree not clean.</summary>
        public Queue<string?> Heads { get; init; } = new();

        public string Prefix { get; init; } = "";

        public IReadOnlyList<string> Hidden { get; init; } = [];

        public bool Repository { get; init; } = true;

        /// <summary>What happens to the tree while the plan is built and waits for a yes.</summary>
        public Action? WhilePlanning { get; init; }

        /// <summary>The build of a written part fails, as a team's code the merge broke would.</summary>
        public bool BuildFails { get; init; }

        /// <summary>The files git still lists as unmerged; empty for a resolved tree.</summary>
        public IReadOnlyList<string> Unmerged { get; init; } = [];

        /// <summary>A git merge the stopped run left open, as MERGE_HEAD states; false for a settled tree.</summary>
        public bool MergeOpen { get; init; }

        public PartStep? Step { get; set; }

        public List<PartStep?> Steps { get; } = [];

        /// <summary>The files the writer leaves in conflict; null writes a clean merge.</summary>
        public IReadOnlyList<string>? Conflicts { get; init; }

        /// <summary>The messages the parts were committed with, in order.</summary>
        public List<string> Commits { get; } = [];

        public Manifest? Written { get; set; }

        public Manifest? Next { get; private set; }
        public List<string> Lines { get; } = [];

        /// <summary>What each write was told about the node's merge: true when the merge stands in the tree already.</summary>
        public List<bool> MergeStands { get; } = [];

        public bool OnSources { get; init; }

        /// <summary>The tool's version; the default is the fixture's, a test of a newer tool names its own.</summary>
        public string Tool { get; init; } = ToolVersion;

        public CommandRunner Command() => new(this);

        internal sealed class CommandRunner(Fakes fakes)
        {
            public async Task<ExitCode> RunAsync(Options options, string folder, CancellationToken ct)
            {
                await using var ctx = new CliTestExecutionContext(new DotsKitRunOptions(
                    ToolVersion: fakes.Tool,
                    OnSources: fakes.OnSources,
                    Cooldown: new Cooldown(null, 0),
                    SourcesFolder: () => null,
                    SelfCommand: "dotskit"));
                ctx.Register<IPlanner, Planner>(new Planner(fakes));
                ctx.Register<IPlanWriter, Writer>(new Writer(fakes));
                ctx.Register<IBuilder, Builder>(new Builder(fakes));
                ctx.Register<ITerminal, Terminal>(new Terminal(fakes));
                ctx.Register<IGit, Git>(new Git(fakes));
                ctx.Register<IIgnoredFiles, NoIgnores>(new NoIgnores());
                ctx.Register<IStaging, NoStaging>(new NoStaging());
                ctx.Register<IGitPatterns, NoPatterns>(new NoPatterns());
                ctx.Register<IRandom, FixedRandom>(new FixedRandom(0));
                return await ctx.ActAsync(sp => sp.GetRequiredService<UpgradeCommand>().RunAsync(options, folder, ct));
            }
        }

        private sealed class FixedRandom(int value) : IRandom
        {
            public int Next(int maxValue) => value % maxValue;
        }

        /// <summary>No template output to generate: the registry then holds only the team's own entries.</summary>
        private sealed class NoStaging : IStaging
        {
            public Task<string> BuildAsync(Manifest manifest, bool withSolutionFile, CancellationToken ct) =>
                Task.FromResult(Folders.NewTemp("no-staging"));
        }

        /// <summary>No masks matched: the registry names no path, so only modules decide a part.</summary>
        private sealed class NoPatterns : DotsKit.Ignoring.IGitPatterns
        {
            public Task<IReadOnlyList<DotsKit.Ignoring.PatternMatch>> MatchAsync(string root, IReadOnlyList<DotsKit.Ignoring.PatternFile> files,
                IReadOnlyList<string> candidates, CancellationToken ct) => Task.FromResult<IReadOnlyList<DotsKit.Ignoring.PatternMatch>>([]);
        }

        private sealed class NoIgnores : DotsKit.Merging.IIgnoredFiles
        {
            public Task<IReadOnlySet<string>> InAsync(string root, CancellationToken ct) => Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
        }

        private sealed class Planner(Fakes fakes) : IPlanner
        {
            public Task<Plan> BuildAsync(string root, Manifest? current, Manifest next, DotsKit.Merging.MergeMode mode, CancellationToken ct, PartStep? step = null, bool readPlan = false)
            {
                fakes.Next = next;
                fakes.Step = step;
                fakes.Steps.Add(step);
                fakes.WhilePlanning?.Invoke();
                return Task.FromResult(new Plan(root, next, [], MembershipChange.None));
            }
        }

        private sealed class Writer(Fakes fakes) : IPlanWriter
        {
            public Task<WriteResult> WriteAsync(Plan plan, bool mergeStands, CancellationToken ct)
            {
                fakes.MergeStands.Add(mergeStands);
                var conflicts = fakes.Conflicts ?? [];
                var written = plan.Written(conflicts.Count > 0).WithConflicts(conflicts);
                fakes.Written = written;
                Directory.CreateDirectory(Path.Combine(plan.Root, ".dotskit"));
                File.WriteAllText(Path.Combine(plan.Root, Layout.ManifestPath), written.Serialize());
                return Task.FromResult(fakes.Conflicts is { } stopped ? new WriteResult(stopped, [], []) : WriteResult.Nothing);
            }
        }

        private sealed class Git(Fakes fakes) : IGit
        {
            public Task<bool> IsCleanAsync(string root, CancellationToken ct) => Task.FromResult(fakes.Clean);

            public Task<string?> CleanHeadAsync(string root, CancellationToken ct) =>
                Task.FromResult(fakes.Heads.Count > 0 ? fakes.Heads.Dequeue() : fakes.Clean ? "head" : null);

            public Task<IReadOnlyList<string>> HiddenChangesAsync(string root, CancellationToken ct) => Task.FromResult(fakes.Hidden);

            public Task<bool> IsRepositoryAsync(string root, CancellationToken ct) => Task.FromResult(fakes.Repository);

            public Task<string> PrefixAsync(string root, CancellationToken ct) => Task.FromResult(fakes.Prefix);

            public Task<(string Commit, string Previous)?> CommitUncommittedAsync(string root, string message, CancellationToken ct) => Task.FromResult<(string, string)?>(null);

            public Task UncommitAsync(string root, string commit, CancellationToken ct) => Task.CompletedTask;

            public Task<bool> MergeInProgressAsync(string root, CancellationToken ct) => Task.FromResult(fakes.MergeOpen);

            public Task<IReadOnlySet<string>> ConflictsAsync(string root, CancellationToken ct) =>
                Task.FromResult<IReadOnlySet<string>>(fakes.Unmerged.ToHashSet(StringComparer.Ordinal));

            public Task CommitAsync(string root, string message, CancellationToken ct)
            {
                fakes.Commits.Add(message);
                return Task.CompletedTask;
            }
        }

        private sealed class Builder(Fakes fakes) : IBuilder
        {
            public Task<ProcessResult> BuildAsync(string root, CancellationToken ct) => Task.FromResult(fakes.BuildFails ? new ProcessResult(1, "", "error") : new ProcessResult(0, "", ""));
        }

        private sealed class Terminal(Fakes fakes) : ITerminal
        {
            public void Info(string line) => fakes.Lines.Add(line);

            public void Error(string line) => fakes.Lines.Add(line);

            public bool CanAsk => true;

            public bool Confirm(string question) => false;
        }

        public Task<ExitCode> RunAsync(string root) => Command().RunAsync(Options.Parse(["--yes", "--all-at-once"]), root, CancellationToken.None);
    }

    /// <summary>A solution with an All.sln and, when <paramref name="template"/> is given, a manifest of that version.</summary>
    private static string Solution(string? template)
    {
        var root = Folders.NewTemp("upgrade-command");
        Directory.CreateDirectory(Layout.ServicesOf(root));
        File.WriteAllText(Path.Combine(Layout.ServicesOf(root), "ST.Demo" + Layout.SolutionSuffix), "");
        Directory.CreateDirectory(Path.Combine(Layout.ServicesOf(root), "ST.Demo.Orders"));
        File.WriteAllText(Path.Combine(Layout.ServicesOf(root), "ST.Demo.Orders", "Program.cs"), "");
        if (template is null)
        {
            return root;
        }

        var manifest = new Manifest { Template = template, Solution = ["--NamespaceRoot", "ST", "--ProductName", "Demo"], Services = [["--ServiceNameOrCustom", "Orders"]] };
        Directory.CreateDirectory(Path.Combine(root, ".dotskit"));
        File.WriteAllText(Path.Combine(root, Layout.ManifestPath), manifest.Serialize());
        return root;
    }

    [Test]
    public async Task ASolutionWithoutAManifest_IsSentToInit()
    {
        (await Should.ThrowAsync<InvalidOperationException>(() => new Fakes().RunAsync(Solution(null)))).Message.ShouldContain("dotskit init");
    }

    [Test]
    public async Task ASolutionOfTheToolsVersion_HasNothingToUpgrade()
    {
        var fakes = new Fakes();

        (await fakes.RunAsync(Solution(ToolVersion))).ShouldBe(ExitCode.Done);

        fakes.Next.ShouldBeNull();
        fakes.Lines.ShouldContain($"The solution is of the template {ToolVersion} already.");
    }

    [Test]
    public async Task AnEarlierMinor_IsPlannedToTheToolsVersion()
    {
        var fakes = new Fakes();

        (await fakes.RunAsync(Solution("2.7.0"))).ShouldBe(ExitCode.Done);

        fakes.Next!.Template.ShouldBe(ToolVersion);
        fakes.Lines.ShouldContain(UpgradeGuide.Of("2.7.0", ToolVersion));
    }

    /// <summary>An upgrade across majors is taken, and the run says the guarantee is for the last minor of the major it leaves; inside one major there is no such line.</summary>
    [TestCase("2.7.0", "3.0.0-rc", true)]
    [TestCase("2.7.0", "2.8.0", false)]
    [TestCase("1.4.0", "3.0.0-rc", true)]
    public async Task AnUpgradeAcrossMajors_SaysTheGuaranteeIsForTheLastMinor(string from, string to, bool crossing)
    {
        var fakes = new Fakes { Tool = "3.0.0-rc" };

        (await fakes.Command().RunAsync(Options.Parse(["--yes", "--to", to]), Solution(from), CancellationToken.None)).ShouldBe(ExitCode.Done);

        fakes.Lines.Any(l => l.Contains("clean-run guarantee is for the last minor", StringComparison.Ordinal)).ShouldBe(crossing);
    }

    [Test]
    public async Task ANewerSolution_NamesTheToolUpdate()
    {
        (await Should.ThrowAsync<InvalidOperationException>(() => new Fakes().RunAsync(Solution("2.9.0")))).Message.ShouldContain("dotnet tool update -g SawKing.DotsKit.Tool");
    }

    [Test]
    public async Task ASolutionOf1x_IsTaken_NotSentToTheNotes()
    {
        // Any earlier base is taken: a 1.4.0 solution goes over a part at a time, as 2.9.2 led 1.0.0.
        var result = await new Fakes().RunAsync(Solution("1.4.0"));

        result.ShouldNotBe(ExitCode.Failed);
    }

    [Test]
    public async Task AParameterOfTheTemplate_IsRefused()
    {
        var refused = await Should.ThrowAsync<ArgumentException>(() =>
            new Fakes().Command().RunAsync(Options.Parse(["--Storage", "true"]), Solution("2.7.0"), CancellationToken.None));

        refused.Message.ShouldContain("dotskit new");
    }

    [Test]
    public async Task ForceOnAnUncommittedTree_IsRefused_AsItWouldLoseTheTeamsLines()
    {
        var fakes = new Fakes { Clean = false };

        (await Should.ThrowAsync<ArgumentException>(() =>
            fakes.Command().RunAsync(Options.Parse(["--yes", "--allow-dirty", "--force"]), Solution("2.7.0"), CancellationToken.None)))
            .Message.ShouldContain("--force needs a clean tree");
        fakes.Next.ShouldBeNull();
    }

    [Test]
    public async Task ATreeChangedOrCommittedAfterTheStart_IsNotWrittenOver()
    {
        // Clean at the start; before the write, a file is saved, or a commit made over a clean tree.
        foreach (var later in new string?[] { null, "a commit made meanwhile" })
        {
            var fakes = new Fakes { Heads = new(["head", later]) };

            (await Should.ThrowAsync<InvalidOperationException>(() => fakes.RunAsync(Solution("2.7.0")))).Message.ShouldContain("changed after the command started");
        }
    }

    /// <summary>
    /// The upgrade reads the Messaging value as the release that wrote it left it - no refusal on the way - and the
    /// manifest it ends with says the value in the form of the version it moved to: the tool writes the rename, the
    /// team never edits the manifest for one.
    /// </summary>
    [Test]
    public async Task AMessagingValueOf2x_PassesTheUpgrade_AndEndsInTheFormOfTheTarget()
    {
        var root = Solution("2.7.0");
        var manifest = Manifest.Load(root)! with
        {
            Solution = ["--NamespaceRoot", "ST", "--ProductName", "Demo", "--Messaging", "outbox"],
            Services = [["--ServiceNameOrCustom", "Orders", "--Messaging", "direct"]],
        };
        File.WriteAllText(Path.Combine(root, Layout.ManifestPath), manifest.Serialize());
        var fakes = new Fakes { OnSources = true };

        (await fakes.Command().RunAsync(Options.Parse(["--yes"]), root, CancellationToken.None)).ShouldBe(ExitCode.Done);

        var after = Manifest.Load(root)!;
        after.Template.ShouldBe(TemplateSource.SourcesVersion);
        after.SolutionArgs["Messaging"].ShouldBe("rabbitmq:outbox");
        after.ServiceArgs[0]["Messaging"].ShouldBe("rabbitmq:direct");
    }

    [Test]
    public async Task AnUpgrade_TakesTheSharedPartFirst_ThenTheService_AndTheLastMovesTheVersion()
    {
        var root = Solution("2.7.0");
        var fakes = new Fakes();

        (await fakes.Command().RunAsync(Options.Parse(["--yes"]), root, CancellationToken.None)).ShouldBe(ExitCode.Done);

        fakes.Steps.Select(s => s!.Part).ShouldBe([UpgradeParts.Shared, "ST.Demo.Orders"]);
        fakes.Lines.ShouldContain(l => l.EndsWith(": shared, 1 of 2.", StringComparison.Ordinal));
        fakes.Lines.ShouldContain(l => l.EndsWith(": ST.Demo.Orders, 2 of 2, the last.", StringComparison.Ordinal));
        fakes.Commits.ShouldBe([$"dotskit: the upgrade to {ToolVersion}, part {UpgradeParts.Shared}", $"dotskit: the upgrade to {ToolVersion}, finished"]);
        var merged = Manifest.Load(root)!;
        merged.Template.ShouldBe(ToolVersion);
        merged.Upgrade.ShouldBeNull();
    }

    [Test]
    public async Task AnUpgrade_StopsAtTheFirstPartInConflict_NamesWhatIsLeftAndHowItGoesOn()
    {
        var root = Solution("2.7.0");
        var fakes = new Fakes { Conflicts = ["src/services/ST.Demo.Orders/Program.cs"] };

        (await fakes.Command().RunAsync(Options.Parse(["--yes"]), root, CancellationToken.None)).ShouldBe(ExitCode.Conflicts);

        fakes.Steps.ShouldHaveSingleItem();
        fakes.Commits.ShouldBeEmpty();
        fakes.Lines.ShouldContain($"Conflicts in {UpgradeParts.Shared}: 2 of 2 part(s) of the upgrade to {ToolVersion} left - resolve them, commit, then continue with dotskit upgrade --continue.");
        // The conflicts keep the upgrade open, and the in-flight part is no part of Done until its merge is committed.
        var open = Manifest.Load(root)!.Upgrade!;
        open.To.ShouldBe(ToolVersion);
        open.Done.ShouldBeEmpty();
        open.Parts.ShouldBe([UpgradeParts.Shared, "ST.Demo.Orders"]);
        open.InConflict.ShouldBe(["src/services/ST.Demo.Orders/Program.cs"], "the stopping run writes down the set it left, so the next run measures what is left of it");
    }

    /// <summary>
    /// ADR-010: the run after a resolution says how much of the set a person has settled. Before this the count started
    /// over, and "10 files in conflict" said nothing about whether ten, one or none were still open.
    /// </summary>
    [Test]
    public async Task TheRunAfterAResolution_SaysWhatIsLeftOfTheConflictsItLeft()
    {
        foreach (var (left, said) in new[]
        {
            (Array.Empty<string>(), "The 2 file(s) in conflict are resolved."),
            (["src/services/ST.Demo.Orders/b.cs"], "1 of 2 file(s) in conflict resolved, 1 still to resolve:"),
        })
        {
            var root = Solution("2.7.0");
            var open = Manifest.Load(root)! with
            {
                Upgrade = new UpgradeInProgress { To = ToolVersion, Done = [UpgradeParts.Shared], Parts = [UpgradeParts.Shared, "ST.Demo.Orders"], InConflict = ["src/services/ST.Demo.Orders/a.cs", "src/services/ST.Demo.Orders/b.cs"] },
            };
            File.WriteAllText(Path.Combine(root, Layout.ManifestPath), open.Serialize());
            var fakes = new Fakes { Unmerged = [.. left] };

            await fakes.Command().RunAsync(Options.Parse(["--yes", "--continue"]), root, CancellationToken.None);

            fakes.Lines.ShouldContain(said);
        }
    }

    /// <summary>
    /// ADR-010: the run after a resolution adapts the node its merge left, and never merges it again - a merge over
    /// the person's committed resolution would read it as the team's side and conflict with it anew. The journal says
    /// the merge stands (Adapting, entered from Conflicted); the part after it merges as any part does.
    /// </summary>
    [Test]
    public async Task TheRunAfterAResolution_TakesThePartWithoutMergingItAgain()
    {
        var root = Solution("2.7.0");
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/work\n");
        var open = Manifest.Load(root)! with
        {
            Upgrade = new UpgradeInProgress { To = ToolVersion, Done = [], Parts = [UpgradeParts.Shared, "ST.Demo.Orders"], InConflict = ["src/services/ST.Demo.Orders/Program.cs"] },
        };
        File.WriteAllText(Path.Combine(root, Layout.ManifestPath), open.Serialize());
        StoredPlan.Of([new PlanNode(UpgradeParts.Shared, [], []), new PlanNode("ST.Demo.Orders", [], [])], ToolVersion)
            .At(RunState.Conflicted, UpgradeParts.Shared).Write(root);
        var fakes = new Fakes();

        (await fakes.Command().RunAsync(Options.Parse(["--yes", "--continue"]), root, CancellationToken.None)).ShouldBe(ExitCode.Done);

        fakes.MergeStands.ShouldBe([true, false], "the conflicted part's merge stands in the tree; the part after it merges as any part does");
    }

    /// <summary>
    /// ADR-010: a process that dies between the green build of a node and its commit leaves the journal in Checking
    /// while the manifest states the node done - a look from the journal alone would refuse the next node's Merging.
    /// The journal yields to the manifest's word: the done node goes to Committed, and the next node merges as usual.
    /// The path is the command's own, not the fakes': <see cref="UpgradeCommand"/> reads the journal before
    /// the part, and Checking offers no Merging - the journal goes Committed, then Merging of the next node. Remove
    /// that move and the run throws on the diagram, which is what this test fails with.
    /// </summary>
    [Test]
    public async Task AJournalInCheckingOfADoneNode_IsCarriedToCommitted_TheNextNodeMerges()
    {
        var root = Solution("2.7.0");
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/work\n");
        var open = Manifest.Load(root)! with
        {
            Upgrade = new UpgradeInProgress { To = ToolVersion, Done = [UpgradeParts.Shared], Parts = [UpgradeParts.Shared, "ST.Demo.Orders"] },
        };
        File.WriteAllText(Path.Combine(root, Layout.ManifestPath), open.Serialize());
        StoredPlan.Of([new PlanNode(UpgradeParts.Shared, [], []), new PlanNode("ST.Demo.Orders", [], [])], ToolVersion)
            .At(RunState.Checking, UpgradeParts.Shared).Write(root);
        var fakes = new Fakes();

        (await fakes.Command().RunAsync(Options.Parse(["--yes"]), root, CancellationToken.None)).ShouldBe(ExitCode.Done);

        // The run never says the done node stands - it writes its Committed, the word the manifest already stated.
        fakes.MergeStands.ShouldBe([false], "the done node is committed by the journal, not re-entered; the next node merges as usual");
        var journal = StoredPlan.Load(root);
        (journal is null || journal.State is RunState.Committed or RunState.PausedOnGate or RunState.Conflicted).ShouldBeTrue();
    }

    [Test]
    public async Task AnUpgradeConflictsInItsLastPart_SaysTheRunAfterTheResolutionFinishesIt()
    {
        var root = Solution("2.7.0");
        var manifest = Manifest.Load(root)! with { Upgrade = new UpgradeInProgress { To = ToolVersion, Done = [UpgradeParts.Shared] } };
        File.WriteAllText(Path.Combine(root, Layout.ManifestPath), manifest.Serialize());
        var fakes = new Fakes { Conflicts = ["src/services/ST.Demo.Orders/Program.cs"] };

        (await fakes.Command().RunAsync(Options.Parse(["--yes", "--continue"]), root, CancellationToken.None)).ShouldBe(ExitCode.Conflicts);

        fakes.Lines.ShouldContain($"Conflicts in ST.Demo.Orders, the last part of the upgrade to {ToolVersion}: resolve them, commit, then dotskit upgrade --continue repairs the usings, builds and finishes the upgrade.");
        // The last part counts as merged only once its merge is committed: the stop leaves it out of Done.
        Manifest.Load(root)!.Upgrade!.Done.ShouldBe([UpgradeParts.Shared]);
    }

    [Test]
    public async Task APartWhoseBuildFails_IsNotCommitted_AndTheRunPausesOnTheGate()
    {
        var root = Solution("2.7.0");
        var fakes = new Fakes { BuildFails = true };

        (await fakes.Command().RunAsync(Options.Parse(["--yes"]), root, CancellationToken.None)).ShouldBe(ExitCode.Failed);

        fakes.Steps.ShouldHaveSingleItem();
        fakes.Commits.ShouldBeEmpty();
        fakes.Lines.ShouldContain($"A part of the upgrade to {ToolVersion} is written, and the build fails: fix the build, commit the part, then dotskit upgrade --continue takes the next part.");
        // ADR-010: the run stops in a state of its own, and the tree keeps what was written.
        fakes.Lines.ShouldContain(l => l.Contains($"The part {UpgradeParts.Shared} is written and the build fails"));
        var open = Manifest.Load(root)!.Upgrade!;
        open.PausedOnGate.ShouldBe(UpgradeParts.Shared);
        open.Done.ShouldBeEmpty();
        open.Parts.ShouldBe([UpgradeParts.Shared, "ST.Demo.Orders"]);
        Manifest.Load(root)!.Template.ShouldBe("2.7.0", "the version does not move while the part is not committed");
    }

    /// <summary>
    /// ADR-010: a red gate does not roll back. The run after the fix checks the build again and takes the part again,
    /// over whatever the person committed - a moved HEAD is legal history, not tampering.
    /// </summary>
    [Test]
    public async Task AResumedRun_TakesThePausedPartAgain_AndTheOneAfterIt()
    {
        var root = Solution("2.7.0");
        var paused = Manifest.Load(root)! with
        {
            Upgrade = new UpgradeInProgress { To = ToolVersion, Done = [UpgradeParts.Shared], Parts = [UpgradeParts.Shared, "ST.Demo.Orders"], PausedOnGate = "ST.Demo.Orders" },
        };
        File.WriteAllText(Path.Combine(root, Layout.ManifestPath), paused.Serialize());
        var fakes = new Fakes();

        var code = await fakes.Command().RunAsync(Options.Parse(["--yes", "--continue"]), root, CancellationToken.None);

        code.ShouldBe(ExitCode.Done, fakes.Lines.Count > 0 ? string.Join(" | ", fakes.Lines) : "no line");
        fakes.Lines.ShouldContain(l => l.Contains("paused on ST.Demo.Orders"));
        Manifest.Load(root)!.Template.ShouldBe(ToolVersion);
        Manifest.Load(root)!.Upgrade.ShouldBeNull();
    }

    /// <summary>A resume whose build still fails does not go on, and the manifest keeps the pause for another attempt.</summary>
    [Test]
    public async Task AResumedRun_WithTheBuildStillRed_DoesNotGoOn_AndKeepsThePause()
    {
        var root = Solution("2.7.0");
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/work\n");
        var paused = Manifest.Load(root)! with
        {
            Upgrade = new UpgradeInProgress { To = ToolVersion, Done = [UpgradeParts.Shared], Parts = [UpgradeParts.Shared, "ST.Demo.Orders"], PausedOnGate = "ST.Demo.Orders" },
        };
        File.WriteAllText(Path.Combine(root, Layout.ManifestPath), paused.Serialize());
        StoredPlan.Of([new PlanNode(UpgradeParts.Shared, [], []), new PlanNode("ST.Demo.Orders", [], [])], ToolVersion)
            .At(RunState.PausedOnGate, "ST.Demo.Orders").Write(root);
        var fakes = new Fakes { BuildFails = true };

        var code = await fakes.Command().RunAsync(Options.Parse(["--yes", "--continue"]), root, CancellationToken.None);

        code.ShouldBe(ExitCode.Failed);
        fakes.Lines.ShouldContain("The build still fails, so the run does not go on:");
        fakes.Steps.ShouldBeEmpty();
        Manifest.Load(root)!.Upgrade!.PausedOnGate.ShouldBe("ST.Demo.Orders");
        // The pause is reached the machine's own way (ADR-010): Checking, Advising, then the pause - never a step the
        // diagram refuses, so a journal read after it tells the state it was in.
        StoredPlan.Load(root)!.State.ShouldBe(RunState.PausedOnGate);
        StoredPlan.Load(root)!.Node.ShouldBe("ST.Demo.Orders");
    }

    /// <summary>The manifest refuses a pause on a part it does not have, or on one already done: the state says where to go on.</summary>
    [Test]
    public void APauseOnAPartTheUpgradeDoesNotHave_IsRefusedWhenTheManifestIsRead()
    {
        const string manifest = """{ "template": "2.7.0", "solution": [], "services": [["--ServiceNameOrCustom", "Orders"]], "upgrade": { "to": "2.8.0", "done": [], "parts": ["shared"], "pausedOnGate": "ST.Demo.Orders" } }""";
        const string done = """{ "template": "2.7.0", "solution": [], "services": [["--ServiceNameOrCustom", "Orders"]], "upgrade": { "to": "2.8.0", "done": ["shared"], "parts": ["shared"], "pausedOnGate": "shared" } }""";

        Should.Throw<InvalidOperationException>(() => Manifest.Parse(manifest)).Message.ShouldContain("paused on ST.Demo.Orders, which is not among its parts");
        Should.Throw<InvalidOperationException>(() => Manifest.Parse(done)).Message.ShouldContain("paused on shared, and the part is done already");
    }

    [Test]
    public async Task ContinueWithoutAnUpgradeInProgress_IsRefused()
    {
        (await Should.ThrowAsync<InvalidOperationException>(() =>
            new Fakes().Command().RunAsync(Options.Parse(["--yes", "--continue"]), Solution("2.7.0"), CancellationToken.None)))
            .Message.ShouldContain("No upgrade is in progress");
    }

    [Test]
    public async Task Continue_IsAnOptionOfUpgradeOnly()
    {
        (await Should.ThrowAsync<ArgumentException>(() => Task.Run(() => Options.Parse("new", ["--continue"]))))
            .Message.ShouldContain("dotskit upgrade");
    }

    [Test]
    public async Task AnUpgradeBegunByANewerTool_IsRefusedByAnOlderOne_BeforeAnythingIsPlanned()
    {
        var root = Solution("2.7.0");
        var manifest = Manifest.Load(root)! with { Upgrade = new UpgradeInProgress { To = "2.9.0", Done = [UpgradeParts.Shared] } };
        File.WriteAllText(Path.Combine(root, Layout.ManifestPath), manifest.Serialize());
        var fakes = new Fakes();

        var error = await Should.ThrowAsync<InvalidOperationException>(() => fakes.Command().RunAsync(Options.Parse(["--yes"]), root, CancellationToken.None));

        error.Message.ShouldContain($"newer than dotskit {ToolVersion}");
        fakes.Step.ShouldBeNull();
    }

    [Test]
    public async Task UnderAllowDirty_AFileSavedAfterTheStart_IsNotWrittenOver_AndAnUntouchedTreeIs()
    {
        var root = Solution("2.7.0");
        var program = Path.Combine(Layout.ServicesOf(root), "ST.Demo.Orders", "Program.cs");
        var saved = new Fakes { WhilePlanning = () => File.WriteAllText(program, "// saved in the IDE while the plan waited") };
        var untouched = new Fakes();
        var dirty = Options.Parse(["--yes", "--allow-dirty", "--all-at-once"]);

        var refused = await Should.ThrowAsync<InvalidOperationException>(() => saved.Command().RunAsync(dirty, root, CancellationToken.None));
        await untouched.Command().RunAsync(dirty, root, CancellationToken.None);

        refused.Message.ShouldContain("a file of it or its commit changed after the command started");
        saved.Written.ShouldBeNull();
        untouched.Written.ShouldNotBeNull();
    }

    [Test]
    public async Task AFileGitHidesTheChangesOf_IsNamed_BeforeAnythingIsPlanned()
    {
        var fakes = new Fakes { Hidden = ["src/services/ST.Demo.Orders/appsettings.Development.json"] };

        var refused = await Should.ThrowAsync<InvalidOperationException>(() => fakes.RunAsync(Solution("2.7.0")));

        refused.Message.ShouldContain("appsettings.Development.json (assume-unchanged or skip-worktree)");
        refused.Message.ShouldContain("git update-index --no-assume-unchanged");
        fakes.Next.ShouldBeNull();
    }

    [Test]
    public async Task AnUncleanTree_IsRefused_BeforeAnythingIsPlanned()
    {
        var fakes = new Fakes { Clean = false };

        (await Should.ThrowAsync<InvalidOperationException>(() => fakes.RunAsync(Solution("2.7.0")))).Message.ShouldContain("--allow-dirty");
        fakes.Next.ShouldBeNull();
    }

    /// <summary>
    /// ADR-010, phase 4: a merge the stopped run left open is refused whatever the flags say - --allow-dirty would
    /// commit its conflict markers with one parent, since committing uncommitted changes does not close a merge.
    /// </summary>
    [Test]
    public async Task AMergeTheStoppedRunLeftOpen_IsRefusedUnderAllowDirty_BeforeAnythingIsWritten()
    {
        var root = Solution("2.7.0");
        var manifest = Manifest.Load(root)! with { Upgrade = new UpgradeInProgress { To = ToolVersion, Done = [UpgradeParts.Shared] } };
        File.WriteAllText(Path.Combine(root, Layout.ManifestPath), manifest.Serialize());
        var fakes = new Fakes { MergeOpen = true };

        var error = await Should.ThrowAsync<InvalidOperationException>(
            () => fakes.Command().RunAsync(Options.Parse(["--yes", "--allow-dirty", "--force"]), root, CancellationToken.None));

        error.Message.ShouldContain("A git merge is in progress");
        fakes.Next.ShouldBeNull();
        fakes.Commits.ShouldBeEmpty();
    }

    [Test]
    public async Task ASolutionInAFolderOfItsRepository_IsRefusedTheMerge_BeforeAPlan()
    {
        var refused = new Fakes { Prefix = "backend/" };

        (await Should.ThrowAsync<InvalidOperationException>(() => refused.RunAsync(Solution("2.7.0")))).Message.ShouldContain("in backend of its git repository");

        refused.Next.ShouldBeNull();
    }

    [Test]
    public async Task DecliningWriteConfirmation_DoesNotMarkPausedOnGate_OrCorruptManifest()
    {
        var root = Solution("2.7.0");
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/main\n");
        StoredPlan.Of([new PlanNode(UpgradeParts.Shared, ["README.md"], []) { Gate = true }], ToolVersion).Write(root);
        var fakes = new Fakes();

        var code = await fakes.Command().RunAsync(Options.Parse([]), root, CancellationToken.None);

        code.ShouldBe(ExitCode.Failed);
        fakes.Written.ShouldBeNull();
        Manifest.Load(root)!.Upgrade.ShouldBeNull();
    }
}
