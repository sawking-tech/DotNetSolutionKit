namespace DotsKit.Tests.Scenarios;

/// <summary>
/// A solution made with the template alone, as before dotskit: init describes it, the template generates it
/// again by that description and reproduces every file, and dotskit then adds to it.
/// The scenarios of this folder and what each file checks: README.md beside this file.
/// </summary>
[TestFixture]
[Category(Sandbox.Category)]
[Parallelizable(ParallelScope.All)]
internal sealed class InitScenarios
{
    private const string Reproduced = " files of the template reproduced.";

    /// <summary>The solution with its first service, then each service generated into it, by the template alone.</summary>
    private static async Task<Sandbox> MadeByTheTemplateAsync(string[] solution, params string[][] services)
    {
        var made = await Sandbox.EmptyAsync();
        await GenerateAsync(made, [.. solution, "--solution"]);
        foreach (var service in services)
        {
            await GenerateAsync(made, [.. solution.Where((_, i) => i < 4), .. service]);
        }

        await made.CommitAsync("made by the template alone");
        return made;
    }

    private static async Task GenerateAsync(Sandbox solution, string[] args)
    {
        var result = await solution.DotnetNewAsync([.. args, "--allow-scripts", "yes"]);
        result.Code.ShouldBe(0, result.Output + result.Error);
    }

    [Test]
    public async Task ASolutionWithFlagsOnItsServices_IsReproducedWhole_AndDotskitAddsToIt()
    {
        var solution = await MadeByTheTemplateAsync(
            ["-N", "ST", "-P", "Demo", "-S", "Orders", "--storage", "true", "--mongodb", "true", "--notify", "email", "--messaging", "rabbitmq:outbox", "--audit", "true", "--diff-api", "true", "--feature-flags", "true", "--clickhouse", "true"],
            ["-S", "Billing", "--storage", "true", "--messaging", "rabbitmq:outbox", "--notify", "email", "--audit", "true"],
            ["-S", "Stock", "--hangfire", "false", "--messaging", "rabbitmq:direct", "--clickhouse", "true", "--feature-flags", "true"]);

        var init = await solution.DotskitAsync("init", "--yes");

        init.Code.ShouldBe(0, init.Output + init.Error);
        init.Output.ShouldContain(Reproduced);
        var manifest = Manifest.Parse(solution.Read(Layout.ManifestPath));
        manifest.FindService("Stock")!.IsOn("Hangfire").ShouldBeFalse();
        manifest.FindService("Billing")!["Messaging"].ShouldBe("rabbitmq:outbox");
        await solution.CommitAsync("described");

        var added = await solution.DotskitAsync("new", "-S", "Catalog", "--mongodb", "true", "--yes");
        added.Code.ShouldBe(0, added.Output + added.Error);
    }

    [Test]
    public async Task AServiceAddedToASolutionWithInfisical_GetsTheSecretStore()
    {
        var solution = await MadeByTheTemplateAsync(["-N", "ST", "-P", "Demo", "-S", "Orders", "--infisical", "true"]);
        var init = await solution.DotskitAsync("init", "--yes");
        init.Code.ShouldBe(0, init.Output + init.Error);
        await solution.CommitAsync("described");

        var added = await solution.DotskitAsync("new", "-S", "Catalog", "--yes");

        added.Code.ShouldBe(0, added.Output + added.Error);
        solution.Read("src/services/ST.Demo.Catalog/ST.Demo.Catalog.API/appsettings.json").ShouldContain("\"Infisical\"");
    }

    [Test]
    public async Task ASolutionOfOtherChoices_AndAGateway_IsReproducedWhole()
    {
        var solution = await MadeByTheTemplateAsync(
            ["-N", "ST", "-P", "Demo", "-S", "Orders", "--database", "mssql", "--deploy", "k8s", "--test-framework", "xunit", "--agent", "opencode", "--github-cicd", "true", "--vault", "true", "--infisical", "true", "--hierarchy-rules", "true"],
            ["-S", "Gate", "--api-gateway", "true", "--database", "mssql", "--deploy", "k8s", "--test-framework", "xunit", "--agent", "opencode"],
            ["-S", "Billing", "--database", "mssql", "--deploy", "k8s", "--test-framework", "xunit", "--agent", "opencode", "--vault", "true"]);

        var init = await solution.DotskitAsync("init", "--yes");

        init.Code.ShouldBe(0, init.Output + init.Error);
        init.Output.ShouldContain(Reproduced);
        Manifest.Parse(solution.Read(Layout.ManifestPath)).FindService("Gate")!.IsOn("ApiGateway").ShouldBeTrue();
    }

    [Test]
    public async Task ASolutionOf27FromNuGet_IsReproducedWhole_ByThatVersion()
    {
        var solution = await Sandbox.EmptyAsync();
        var hive = Io.Folders.NewTemp("hive-27");
        (await solution.DotnetAsync("new", "install", "SawKing.DotNetSolutionKit::2.7.0", "--debug:custom-hive", hive)).Code.ShouldBe(0);
        foreach (var args in new[] { new[] { "-S", "Orders", "-M", "false" }, ["-S", "Billing"] })
        {
            var made = await solution.DotnetAsync(["new", "DotNetSolutionKit", "-N", "ST", "-P", "Demo", .. args, "--Storage", "true", "--Messaging", "outbox", "--debug:custom-hive", hive]);
            made.Code.ShouldBe(0, made.Output + made.Error);
        }
        // 2.7 left a service out of All.sln until manual-add-projects.sh, which adds it as this does.
        await new DotsKit.Solutions.SolutionProjects(new Io.ProcessRunner()).AddMissingAsync(solution.Root, CancellationToken.None);
        await solution.CommitAsync("made by the template 2.7.0");

        var init = await solution.DotskitAsync("init", "--yes");

        init.Code.ShouldBe(0, init.Output + init.Error);
        init.Output.ShouldContain(Reproduced);
        Manifest.Parse(solution.Read(Layout.ManifestPath)).Template.ShouldBe("2.7.0");
    }

    [Test]
    public async Task AServiceTheTemplateAddedToASolutionOfDotskit_IsAddedToItsManifest()
    {
        var solution = await Sandbox.SolutionAsync();
        await GenerateAsync(solution, ["-N", "ST", "-P", "Demo", "-S", "Stock", "--http-port", "5100"]);
        await solution.CommitAsync("a service by the template alone");

        var init = await solution.DotskitAsync("init", "--yes");

        init.Code.ShouldBe(0, init.Output + init.Error);
        init.Output.ShouldContain(Reproduced);
        Manifest.Parse(solution.Read(Layout.ManifestPath)).FindService("Stock")!.Port.ShouldBe(5100);
    }
}
