using DotsKit.Generation;
using DotsKit.Io;

namespace DotsKit.Tests.Generation;

/// <summary>Verifies <see cref="DotnetNewTemplate.TryCloneInstalled"/> skips redundant <c>dotnet new install</c> calls.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class TemplateHiveCloneTests
{
    private sealed class RecordingRunner : IProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<ProcessResult> RunAsync(string program, IReadOnlyList<string> args, string workingDirectory, CancellationToken ct,
            IReadOnlyDictionary<string, string>? environment = null, string? input = null)
        {
            Calls.Add(args);
            if (args.Count >= 3 && args[0] == "new" && args[1] == "install")
            {
                var hiveIndex = args.ToList().IndexOf("--debug:custom-hive");
                if (hiveIndex >= 0 && hiveIndex + 1 < args.Count)
                {
                    var hive = args[hiveIndex + 1];
                    Directory.CreateDirectory(hive);
                    File.WriteAllText(Path.Combine(hive, "packages.json"), "{}");
                }
            }

            return Task.FromResult(new ProcessResult(0, "", ""));
        }
    }

    [Test]
    public async Task TryCloneInstalled_ReturnsNullBeforeInstall_AndClonesHiveWithoutReinstallingAfter()
    {
        var runner = new RecordingRunner();
        var template = new DotnetNewTemplate(_ => Task.FromResult("pkg@4.0.0"), runsScripts: false, runner);

        template.TryCloneInstalled().ShouldBeNull();

        var out1 = Folders.NewTemp("clone-out-1");
        await template.GenerateAsync(TemplateArgs.Empty, "4.0.0", out1, CancellationToken.None);

        var clone = template.TryCloneInstalled();
        clone.ShouldNotBeNull();

        var out2 = Folders.NewTemp("clone-out-2");
        await clone.GenerateAsync(TemplateArgs.Empty, "4.0.0", out2, CancellationToken.None);

        // Only 1 install across both templates; 2 generate calls using distinct custom hives.
        runner.Calls.Count(c => c.Count >= 2 && c[0] == "new" && c[1] == "install").ShouldBe(1);
        var generateHives = runner.Calls
            .Where(c => c.Count >= 2 && c[0] == "new" && c[1] != "install")
            .Select(c => c[c.ToList().IndexOf("--debug:custom-hive") + 1])
            .ToList();
        generateHives.Count.ShouldBe(2);
        generateHives[0].ShouldNotBe(generateHives[1]);
        File.Exists(Path.Combine(generateHives[1], "packages.json")).ShouldBeTrue();
    }
}
