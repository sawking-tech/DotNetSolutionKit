using DotsKit.Io;
using DotsKit.Merging;

namespace DotsKit.Tests.Merging;

/// <summary>
/// The union the formatter reads: no formatter runs, the copy is inspected as the two dotnet calls leave it. What
/// this proves is the half no real run can see - that the union carries the formatter's own name, that the copy's own
/// file is put back, and that the layout rules reach the union at the threshold the formatter applies.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class StyleFormatTests
{
    private const string Template = "root = true\n[*.cs]\ndotnet_diagnostic.IDE0005.severity = suggestion\n";

    /// <summary>A runner that records each call and leaves the tree as it found it; the second call is the style pass.</summary>
    private sealed class Recording : IProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<ProcessResult> RunAsync(string program, IReadOnlyList<string> args, string workingDirectory, CancellationToken ct,
            IReadOnlyDictionary<string, string>? environment = null, string? input = null)
        {
            Calls.Add(args);
            return Task.FromResult(new ProcessResult(0, "", ""));
        }
    }

    /// <summary>A solution tree with one changed C# file and its own .editorconfig.</summary>
    private static (string Root, string Tree) Solution()
    {
        var root = Folders.NewTemp("team");
        File.WriteAllText(Path.Combine(root, ".editorconfig"), "root = true\n[*.cs]\nindent_size = 2\n");
        var tree = Folders.NewTemp("styled-tree");
        Directory.CreateDirectory(Path.Combine(tree, "src", "App"));
        File.WriteAllText(Path.Combine(tree, "src", "App", "Thing.cs"), "namespace App;\npublic class Thing { }\n");
        File.WriteAllText(Path.Combine(tree, ".editorconfig"), "root = true\n[*.cs]\nindent_size = 4\n");
        File.WriteAllText(Path.Combine(tree, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        File.WriteAllText(Path.Combine(tree, "App.sln"), "");
        return (root, tree);
    }

    /// <summary>The union is the file the formatter reads, and no flag below its default threshold is passed.</summary>
    [Test]
    public async Task TheStylePass_RunsWithoutSeverity()
    {
        var (root, tree) = Solution();
        var runner = new Recording();
        var format = new DotnetFormat(runner, () => Template);

        await format.LaidOutAsync(root, tree, ["src/App/Thing.cs"], CancellationToken.None);

        runner.Calls.SelectMany(c => c).ShouldNotContain("--severity");
    }

    /// <summary>The copy the formatter reads holds the union, not the file the tree came with.</summary>
    [Test]
    public async Task TheUnion_IsTheFileTheFormatterReads()
    {
        var (root, tree) = Solution();
        var union = "";
        var runner = new Reading(path => union = File.Exists(path) ? File.ReadAllText(path) : "");
        var format = new DotnetFormat(runner, () => Template);

        await format.LaidOutAsync(root, tree, ["src/App/Thing.cs"], CancellationToken.None);

        union.ShouldContain("dotnet_diagnostic.IDE0005.severity = warning");
    }

    /// <summary>Reads the union when the formatter would: after the workspace exists, before the run puts its own file back.</summary>
    private sealed class Reading(Action<string> read) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(string program, IReadOnlyList<string> args, string workingDirectory, CancellationToken ct,
            IReadOnlyDictionary<string, string>? environment = null, string? input = null)
        {
            // The layout pass runs first, and a run of it has the union in place; the style pass has it too.
            read(Path.Combine(workingDirectory, ".editorconfig"));
            return Task.FromResult(new ProcessResult(0, "", ""));
        }
    }

    [Test]
    public async Task TheCopysOwnEditorconfig_IsPutBack_AfterTheRun()
    {
        var (root, tree) = Solution();
        var format = new DotnetFormat(new Recording(), () => Template);

        var styled = await format.LaidOutAsync(root, tree, ["src/App/Thing.cs"], CancellationToken.None);

        File.ReadAllText(Path.Combine(styled, ".editorconfig")).ShouldBe("root = true\n[*.cs]\nindent_size = 4\n");
    }

    /// <summary>The team's file is theirs: the run never writes it, whatever the union holds.</summary>
    [Test]
    public async Task TheTeamsOwnFile_IsNeverWritten()
    {
        var (root, tree) = Solution();
        var before = File.ReadAllText(Path.Combine(root, ".editorconfig"));
        var format = new DotnetFormat(new Recording(), () => Template);

        await format.LaidOutAsync(root, tree, ["src/App/Thing.cs"], CancellationToken.None);

        File.ReadAllText(Path.Combine(root, ".editorconfig")).ShouldBe(before);
    }

    [Test]
    public async Task EarlyReturn_ResetsFormattedCountToZero()
    {
        var (root, tree) = Solution();
        var runner = new MutatingRunner();
        var format = new DotnetFormat(runner, () => Template);

        await format.LaidOutAsync(root, tree, ["src/App/Thing.cs"], CancellationToken.None);
        format.Formatted.ShouldBe(1);

        await format.LaidOutAsync(root, tree, [], CancellationToken.None);
        format.Formatted.ShouldBe(0);
    }

    private sealed class MutatingRunner : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(string program, IReadOnlyList<string> args, string workingDirectory, CancellationToken ct,
            IReadOnlyDictionary<string, string>? environment = null, string? input = null)
        {
            var file = Path.Combine(workingDirectory, "src", "App", "Thing.cs");
            if (File.Exists(file))
            {
                File.WriteAllText(file, "namespace App;\npublic class Thing { }\n// formatted\n");
            }

            return Task.FromResult(new ProcessResult(0, "", ""));
        }
    }
}
