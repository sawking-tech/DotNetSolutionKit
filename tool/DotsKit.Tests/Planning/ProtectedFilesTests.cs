using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Core.Planning;

namespace DotsKit.Tests.Planning;

/// <summary>
/// The registry of files with a wide blast radius (ADR-010): how a file is read, what a class the tool does not know
/// is, which entry wins where the team's file names a pattern of the template's, and what a mask matches. The match is
/// git's own, so the tests that need it run the real git; the reading of the file needs no repository.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class ProtectedFilesTests
{
    private static string Tree(params string[] files)
    {
        var root = Folders.NewTemp("registry");
        foreach (var file in files)
        {
            var full = Path.Combine(root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "");
        }

        return root;
    }

    private static void Put(string root, string relative, string text)
    {
        var full = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static string Registry(params string[] entries) =>
        $$"""{"schemaVersion": 1, "files": [{{string.Join(", ", entries)}}]}""";

    private static string Entry(string pattern, string @class = "mergeable", bool gate = false, bool allowForce = false) =>
        $$"""{"pattern": "{{pattern}}", "class": "{{@class}}", "gate": {{(gate ? "true" : "false")}}, "allowForce": {{(allowForce ? "true" : "false")}}, "rationale": "why"}""";

    [Test]
    public void ATemplateWithoutTheRegistry_HasNoEntries()
    {
        ProtectedRegistry.Load(Tree(), templateTree: null).Files.ShouldBeEmpty();
        ProtectedRegistry.Load(Tree(), Tree()).Files.ShouldBeEmpty();
    }

    [Test]
    public void AnEntry_IsReadWithItsFacts_AndAPropertyLeftOutIsNoStatement()
    {
        var tree = Tree();
        Put(tree, Layout.ProtectedFilesPath, """
            {"schemaVersion": 1, "files": [
              {"pattern": "Directory.Build.props", "class": "composable", "gate": true, "rationale": "every project below it"},
              {"pattern": "version.json", "class": "structural-aggregator"}
            ]}
            """);

        var registry = ProtectedRegistry.Load(Tree(), tree);

        registry.SchemaVersion.ShouldBe(1);
        registry.Files.ShouldBe([
            new ProtectedFile("Directory.Build.props", FileClass.Composable, Gate: true, AllowForce: false, "every project below it",
                StatesAllowForce: false),
            // A property the file leaves out is no statement, not a negative one: absence of gate asks for the check,
            // absence of allowForce keeps --force off - and neither reads as the file having said "no".
            new ProtectedFile("version.json", FileClass.StructuralAggregator, Gate: true, AllowForce: false, "",
                StatesGate: false, StatesAllowForce: false, StatesRationale: false),
        ], customMessage: "a missing gate asks for the check; a missing allowForce keeps --force off - absence is no statement");
    }

    /// <summary>
    /// ADR-010: where the template's rules and a team's file name the same path, the stricter value wins on each atom
    /// separately - a team may tighten allowForce without restating the gate, the class or the rationale.
    /// </summary>
    [Test]
    public void ATeamsEntry_IsMergedByAtom_WithTheTemplates()
    {
        var solution = Tree();
        var template = Tree();
        Put(template, Layout.ProtectedFilesPath, Registry(
            Entry("Directory.Build.props", "composable", gate: true)));
        Put(solution, Layout.ProtectedFilesLocalPath, """
            {"files": [{"pattern": "Directory.Build.props", "allowForce": false}]}
            """);

        var registry = ProtectedRegistry.Load(solution, template);

        // The template's entry says "why"; the team's says nothing of it, so the merged entry keeps the template's word.
        registry.Files.Single().ShouldBe(new ProtectedFile("Directory.Build.props", FileClass.Composable,
            Gate: true, AllowForce: false, "why", StatesAllowForce: true),
            customMessage: "the team answered --force alone: the template's gate, class and rationale stay, and the merged entry states them all");
    }

    /// <summary>
    /// Which of two entries for one pattern answers a path would be the file order's to decide, so a pattern named
    /// twice in one file is refused with both positions rather than read as whichever line came last.
    /// </summary>
    [Test]
    public void APatternNamedTwiceInOneFile_IsRefused()
    {
        var tree = Tree();
        Put(tree, Layout.ProtectedFilesPath, """
            {"files": [
              {"pattern": "version.json", "class": "atomic", "gate": true},
              {"pattern": "version.json", "class": "mergeable", "gate": false}
            ]}
            """);

        Should.Throw<InvalidOperationException>(() => ProtectedRegistry.Load(Tree(), tree))
            .Message.ShouldContain("twice, at position 1 and 2");
    }

    [TestCase("composable", FileClass.Composable)]
    [TestCase("Composable", FileClass.Composable)]
    [TestCase("cascading", FileClass.Cascading)]
    [TestCase("structural-aggregator", FileClass.StructuralAggregator)]
    [TestCase("mergeable", FileClass.Mergeable)]
    [TestCase("atomic", FileClass.Atomic)]
    [TestCase("opaque", FileClass.Opaque)]
    [TestCase("something-a-newer-template-added", FileClass.Opaque)]
    [TestCase(null, FileClass.Opaque)]
    public void AClassTheToolDoesNotKnow_DegradesToOpaque_NeverStoppingTheRead(string? name, FileClass expected)
    {
        var tree = Tree();
        Put(tree, Layout.ProtectedFilesPath,
            $$"""{"schemaVersion": 1, "files": [{"pattern": "global.json", "class": {{(name is null ? "null" : $"\"{name}\"")}}}]}""");

        ProtectedRegistry.Load(Tree(), tree).Files.Single().Class.ShouldBe(expected);
    }

    /// <summary>
    /// The schema is open: a newer template may add a property, and a 3.0 tool reads the entry and skips it. The reverse
    /// - a tool that refused what it did not know - could not read a template that adds a field.
    /// </summary>
    [Test]
    public void APropertyTheToolDoesNotKnow_IsIgnored_AndTheEntryIsRead()
    {
        var tree = Tree();
        Put(tree, Layout.ProtectedFilesPath,
            """{"schemaVersion": 2, "files": [{"pattern": "global.json", "class": "atomic", "stage": "root", "impact": ["build"]}]}""");

        var registry = ProtectedRegistry.Load(Tree(), tree);

        registry.SchemaVersion.ShouldBe(2);
        registry.Files.Single().Class.ShouldBe(FileClass.Atomic);
    }

    [Test]
    public void TheTeamsFile_AddsItsOwnEntries_AndWinsWhereItNamesAPatternOfTheTemplates()
    {
        var solution = Tree();
        var template = Tree();
        Put(template, Layout.ProtectedFilesPath, Registry(
            Entry("Directory.Build.props", "composable", gate: true),
            Entry("version.json", "structural-aggregator", gate: true)));
        Put(solution, Layout.ProtectedFilesLocalPath, Registry(
            Entry("src/our-hub/Hub.props", "composable", gate: true),
            Entry("version.json", "atomic")));

        var registry = ProtectedRegistry.Load(solution, template);

        registry.Files.Select(f => (f.Pattern, f.Class)).ShouldBe([
            ("Directory.Build.props", FileClass.Composable),
            ("version.json", FileClass.Atomic),
            ("src/our-hub/Hub.props", FileClass.Composable),
        ], customMessage: "the team's entry stands where the template's does, and its own pattern goes after them all");
    }

    /// <summary>
    /// A pattern answers for one entry, and the entries keep one per line: an entry with no pattern would move every
    /// entry below it onto another line, so it is refused and named rather than dropped.
    /// </summary>
    [Test]
    public void AnEntryWithNoPattern_IsRefused_NotDropped()
    {
        var tree = Tree();
        Put(tree, Layout.ProtectedFilesPath, """{"files": [{"class": "atomic"}, {"pattern": "version.json"}]}""");

        Should.Throw<InvalidOperationException>(() => ProtectedRegistry.Load(Tree(), tree)).Message.ShouldContain("no pattern at position 1");
    }

    [Test]
    public void AFileThatIsNotJson_IsRefusedWithWhatToDo()
    {
        var tree = Tree();
        Put(tree, Layout.ProtectedFilesPath, "{ not json");

        Should.Throw<InvalidOperationException>(() => ProtectedRegistry.Load(Tree(), tree)).Message.ShouldContain("put it back from git");
    }

    /// <summary>
    /// The masks are git's own, so a path and a mask mean what they mean in <c>.dotskitignore</c>: a pattern with no
    /// slash matches at any depth, a folder takes its subtree, and a later entry over an earlier one.
    /// </summary>
    [Test]
    public async Task AMask_MatchesTheWayGitignoreDoes_AndTheTeamsEntryWins()
    {
        var solution = Tree();
        var template = Tree();
        Put(template, Layout.ProtectedFilesPath, Registry(
            Entry("Directory.Build.props", "composable", gate: true),
            Entry(".github/workflows/*.yml", "mergeable", gate: true),
            Entry("version.json", "structural-aggregator")));
        Put(solution, Layout.ProtectedFilesLocalPath, Registry(Entry("version.json", "atomic")));
        var registry = ProtectedRegistry.Load(solution, template);
        string[] paths = ["Directory.Build.props", "src/Directory.Build.props", ".github/workflows/ci.yml", "version.json", "src/App.cs"];
        var patterns = new GitPatterns(new ProcessRunner());

        var found = await registry.MatchAsync(solution, patterns, paths, CancellationToken.None);

        found.Keys.Order(StringComparer.Ordinal).ShouldBe([".github/workflows/ci.yml", "Directory.Build.props", "src/Directory.Build.props", "version.json"]);
        found["Directory.Build.props"].Class.ShouldBe(FileClass.Composable);
        found["src/Directory.Build.props"].ShouldBe(found["Directory.Build.props"],
            "a pattern with no slash matches at any depth, as gitignore reads it: a build props in a subfolder acts on what is below it too");
        found["version.json"].Class.ShouldBe(FileClass.Atomic, "the team's entry is the later one");
        found.ContainsKey("src/App.cs").ShouldBeFalse("an ordinary file is no entry of the registry");
    }

    [Test]
    public async Task ARegistryWithNoEntry_MatchesNothing()
    {
        var tree = Tree();

        var found = await ProtectedRegistry.Empty.MatchAsync(tree, new GitPatterns(new ProcessRunner()), ["a.cs"], CancellationToken.None);

        found.ShouldBeEmpty();
    }

    /// <summary>
    /// The agents' own files are no project of the solution and no module of it: the registry names them, so the
    /// derivation gives them the shared part instead of stopping the run on a path it cannot place.
    /// </summary>
    [Test]
    public async Task TheAgentsFilesOfTheTemplate_AreTheSharedPart_NotAStopOfTheDerivation()
    {
        var tools = Tree();
        var registry = new ProtectedRegistry(
            [new ProtectedFile(".claude/**", FileClass.Mergeable, Gate: false, AllowForce: true, "the agent's skills")], 1);
        var patterns = new GitPatterns(new ProcessRunner());
        var files = new[] { ".claude/skills/self-review/SKILL.md", ".claude/settings.json" };

        var matched = await registry.MatchAsync(tools, patterns, files, CancellationToken.None);

        matched.Keys.ShouldBe(files, ignoreOrder: true);
        var map = PartMap.Of(["src/common/ST.Demo.Common/ST.Demo.Common.csproj", .. files]);
        map.PartOf(files[0], matched.ContainsKey).ShouldBe(UpgradeParts.Shared);
    }

    [Test]
    public async Task NegatedPattern_UnprotectsMatchingFile()
    {
        var root = Io.Folders.NewTemp("protected-neg");
        Directory.CreateDirectory(Path.Combine(root, ".dotskit"));
        File.WriteAllText(Path.Combine(root, ".dotskit/protected-files.local.json"), """
            {
              "files": [
                { "pattern": "*.props", "class": "composable", "gate": true, "allowForce": false, "rationale": "props" },
                { "pattern": "!local.props", "class": "mergeable", "gate": false, "allowForce": true, "rationale": "unprotect" }
              ]
            }
            """);

        var registry = ProtectedRegistry.Load(root, null);
        var matched = await registry.MatchAsync(root, new DotsKit.Ignoring.GitPatterns(new Io.ProcessRunner()), ["Directory.Build.props", "local.props"], CancellationToken.None);

        matched.ContainsKey("Directory.Build.props").ShouldBeTrue();
        matched.ContainsKey("local.props").ShouldBeFalse("A negated !pattern should unprotect, not protect");
    }

    [Test]
    public void SchemaV2Atoms_JoinStricterValuesAcrossTemplateAndLocalOverrides()
    {
        var templateTree = Io.Folders.NewTemp("protected-v2-tpl");
        var solutionRoot = Io.Folders.NewTemp("protected-v2-sol");
        Directory.CreateDirectory(Path.Combine(templateTree, ".dotskit"));
        Directory.CreateDirectory(Path.Combine(solutionRoot, ".dotskit"));

        File.WriteAllText(Path.Combine(templateTree, ".dotskit/protected-files.json"), """
            {
              "schemaVersion": 2,
              "files": [
                {
                  "pattern": "deploy/compose.yml",
                  "class": "mergeable",
                  "impact": "none",
                  "stage": "absorbed",
                  "merge": "auto",
                  "gate": false,
                  "allowForce": true,
                  "rationale": "compose"
                }
              ]
            }
            """);

        File.WriteAllText(Path.Combine(solutionRoot, ".dotskit/protected-files.local.json"), """
            {
              "schemaVersion": 2,
              "files": [
                {
                  "pattern": "deploy/compose.yml",
                  "impact": "horizontal",
                  "merge": "preserve-user",
                  "gate": true,
                  "allowForce": false
                }
              ]
            }
            """);

        var registry = ProtectedRegistry.Load(solutionRoot, templateTree);
        var entry = registry.Files.ShouldHaveSingleItem();

        entry.Atoms.Impact.ShouldBe(FileImpact.Horizontal);
        entry.Atoms.Stage.ShouldBe(FileStage.Absorbed);
        entry.Atoms.Merge.ShouldBe(FileMerge.PreserveUser);
        entry.Atoms.Gate.ShouldBeTrue();
        entry.Atoms.AllowForce.ShouldBeFalse();
    }

    [Test]
    public void SchemaV2Atoms_WeakerLocalClassDoesNotWeakenTemplateAtoms()
    {
        var templateTree = Io.Folders.NewTemp("protected-v2-atomic-tpl");
        var solutionRoot = Io.Folders.NewTemp("protected-v2-atomic-sol");
        Directory.CreateDirectory(Path.Combine(templateTree, ".dotskit"));
        Directory.CreateDirectory(Path.Combine(solutionRoot, ".dotskit"));

        File.WriteAllText(Path.Combine(templateTree, ".dotskit/protected-files.json"), """
            {
              "schemaVersion": 2,
              "files": [
                { "pattern": "global.json", "class": "atomic", "gate": true, "allowForce": false, "rationale": "sdk" }
              ]
            }
            """);
        File.WriteAllText(Path.Combine(solutionRoot, ".dotskit/protected-files.local.json"), """
            {
              "schemaVersion": 2,
              "files": [
                { "pattern": "global.json", "class": "mergeable" }
              ]
            }
            """);

        var entry = ProtectedRegistry.Load(solutionRoot, templateTree).Files.ShouldHaveSingleItem();

        entry.Atoms.Impact.ShouldBe(FileImpact.Both);
        entry.Atoms.Stage.ShouldBe(FileStage.Self);
        entry.Atoms.Merge.ShouldBe(FileMerge.ManualOnly);
    }
}
