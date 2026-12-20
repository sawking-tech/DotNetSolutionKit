using System.Text.Json.Nodes;
using DotsKit.Commands;
using DotsKit.Core.Planning;
using DotsKit.Generation;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.PackageUpdates;
using DotsKit.Solutions;

namespace DotsKit.Tests.Planning;

/// <summary>
/// What an upgrade adds to the merge of dotskit new: the package policy, the files the template moved, the build's
/// errors by project. On real files and the real git where they touch them.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class UpgradePartsTests
{
    private const string Central = "src/Directory.Packages.props";

    private static string Props(params (string Name, string Version)[] packages) =>
        "<Project>\n  <ItemGroup>\n"
        + string.Concat(packages.Select(p => $"    <PackageVersion Include=\"{p.Name}\" Version=\"{p.Version}\" />\n"))
        + "  </ItemGroup>\n</Project>\n";

    private static void Put(string root, string path, string text)
    {
        var full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    [TestCase(PackagePolicy.Minor, "8.0.4", "8.1.0", false, "8.1.0")]
    [TestCase(PackagePolicy.Minor, "8.0.4", "9.0.0", false, "8.0.4")]
    [TestCase(PackagePolicy.Minor, "8.0.4", "9.0.0", true, "9.0.0")]
    [TestCase(PackagePolicy.Patch, "8.0.4", "8.0.11", false, "8.0.11")]
    [TestCase(PackagePolicy.Patch, "8.0.4", "8.1.0", false, "8.0.4")]
    [TestCase(PackagePolicy.None, "8.0.4", "8.0.11", false, "8.0.4")]
    public void APackage_TakesWhatThePolicyLets(string updates, string had, string brought, bool majorUpgrade, string takes)
    {
        new PackagePolicy { Updates = updates }.Decide("Npgsql", had, brought, majorUpgrade).Version.ShouldBe(takes);
    }

    [Test]
    public void APinnedPackage_KeepsItsVersion_AndTheReportSaysWhatTheTemplateBrings()
    {
        var decision = new PackagePolicy { Pinned = new() { ["Npgsql"] = "8.0.4" } }.Decide("Npgsql", "8.0.4", "8.0.11", false);

        decision.Version.ShouldBe("8.0.4");
        decision.Line.ShouldBe("pinned on 8.0.4, the template brings 8.0.11");
    }

    [Test]
    public void APackageTheTemplateDrops_KeepsItsVersion_WhileAProjectOfThePartsNotMergedYetReferencesIt()
    {
        var before = Folders.NewTemp("p-before");
        var step = Folders.NewTemp("p-step");
        Put(before, Central, Props(("Npgsql", "8.0.4"), ("Polly", "8.4.1"), ("Gone", "1.0.0")));
        Put(step, Central, Props(("Npgsql", "8.0.11")));
        Put(step, "src/services/ST.Demo.Orders/ST.Demo.Orders.Infrastructure/ST.Demo.Orders.Infrastructure.csproj",
            "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"Polly\" />\n    <PackageReference Include=\"Npgsql\" />\n  </ItemGroup>\n</Project>\n");

        var solution = Folders.NewTemp("p-solution");

        PackageVersions.KeepReferenced(step, before, solution);
        var kept = PackageVersions.Read(File.ReadAllText(Path.Combine(step, Central)));
        PackageVersions.KeepReferenced(step, before, solution);

        kept.ShouldBe(new Dictionary<string, string> { ["Npgsql"] = "8.0.11", ["Polly"] = "8.4.1" });
        File.ReadAllText(Path.Combine(step, Central)).Split("Include=\"Polly\"").Length.ShouldBe(2, "kept once, however many runs");
        File.ReadAllText(Path.Combine(step, Central)).ShouldEndWith("    <PackageVersion Include=\"Polly\" Version=\"8.4.1\" />\n  </ItemGroup>\n</Project>\n");
    }

    [Test]
    public void APackageTheTemplateDrops_KeepsItsVersion_WhileAProjectOfTheTeamsReferencesIt()
    {
        var before = Folders.NewTemp("t-before");
        var next = Folders.NewTemp("t-next");
        var solution = Folders.NewTemp("t-solution");
        Put(before, Central, Props(("Npgsql", "8.0.4"), ("Moq", "4.20.0")));
        Put(next, Central, Props(("Npgsql", "8.0.11")));
        Put(solution, "src/services/ST.Demo.Orders/ST.Demo.Orders.Reports/ST.Demo.Orders.Reports.csproj",
            "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"Moq\" />\n  </ItemGroup>\n</Project>\n");

        PackageVersions.KeepReferenced(next, before, solution);

        PackageVersions.Read(File.ReadAllText(Path.Combine(next, Central))).ShouldBe(new Dictionary<string, string> { ["Npgsql"] = "8.0.11", ["Moq"] = "4.20.0" });
    }

    [Test]
    public void APackageTheTemplateDrops_IsNotKeptForAProjectOfItsOwnThatTheUpgradeReplaces()
    {
        var before = Folders.NewTemp("replaced-before");
        var next = Folders.NewTemp("replaced-next");
        var solution = Folders.NewTemp("replaced-solution");
        const string project = "src/common/ST.Demo.Common.Infrastructure/ST.Demo.Common.Infrastructure.csproj";
        Put(before, Central, Props(("Npgsql", "8.0.4"), ("MassTransit.RabbitMQ", "8.4.1")));
        Put(next, Central, Props(("Npgsql", "8.0.11")));
        Put(before, project, "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"MassTransit.RabbitMQ\" />\n  </ItemGroup>\n</Project>\n");
        Put(next, project, "<Project>\n  <ItemGroup>\n  </ItemGroup>\n</Project>\n");
        Put(solution, project, "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"MassTransit.RabbitMQ\" />\n  </ItemGroup>\n</Project>\n");

        PackageVersions.KeepReferenced(next, before, solution);

        PackageVersions.Read(File.ReadAllText(Path.Combine(next, Central)))
            .ShouldBe(new Dictionary<string, string> { ["Npgsql"] = "8.0.11" });
    }

    [Test]
    public void APackageOfTheTeamsOwn_KeepsItsCentralLine_WhichNoOutputOfTheTemplateDeclares()
    {
        var before = Folders.NewTemp("own-before");
        var next = Folders.NewTemp("own-next");
        var solution = Folders.NewTemp("own-solution");
        Put(before, Central, Props(("Npgsql", "8.0.4")));
        Put(next, Central, Props(("Npgsql", "8.0.11")));
        Put(solution, Central, Props(("Npgsql", "8.0.4"), ("Scriban", "5.10.0")));
        Put(solution, "src/services/ST.Demo.Billing/ST.Demo.Billing.Application/ST.Demo.Billing.Application.csproj",
            "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"Scriban\" />\n  </ItemGroup>\n</Project>\n");

        PackageVersions.KeepReferenced(next, before, solution);

        PackageVersions.Read(File.ReadAllText(Path.Combine(next, Central))).ShouldBe(new Dictionary<string, string> { ["Npgsql"] = "8.0.11", ["Scriban"] = "5.10.0" });
    }

    [Test]
    public void APackageOfASolutionOf1x_WhoseCentralFileIsAtItsRoot_KeepsItsVersion()
    {
        var before = Folders.NewTemp("root-before");
        var next = Folders.NewTemp("root-next");
        var solution = Folders.NewTemp("root-solution");
        Put(before, Central, Props(("Npgsql", "8.0.4")));
        Put(next, Central, Props(("Npgsql", "8.0.11")));
        // A solution of 1.x declares its versions in Directory.Packages.props at the root, not under src.
        Put(solution, "Directory.Packages.props", Props(("Npgsql", "8.0.4"), ("Scriban", "7.0.0")));
        Put(solution, "src/services/ST.Demo.Billing/ST.Demo.Billing.Application/ST.Demo.Billing.Application.csproj",
            "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"Scriban\" />\n  </ItemGroup>\n</Project>\n");

        PackageVersions.KeepReferenced(next, before, solution);

        PackageVersions.Read(File.ReadAllText(Path.Combine(next, Central))).ShouldBe(new Dictionary<string, string> { ["Npgsql"] = "8.0.11", ["Scriban"] = "7.0.0" });
    }

    [Test]
    public void APinHoldsAPackage_AFlagsFileMovesByUpdate()
    {
        var before = Folders.NewTemp("update-before");
        var next = Folders.NewTemp("update-next");
        Put(before, Central, Props(("Microsoft.IdentityModel.Tokens", "7.1.2")));
        Put(next, Central, Props(("Microsoft.IdentityModel.Tokens", "7.1.2")));
        Put(next, "src/package-versions/notify-email.props",
            "<Project>\n  <ItemGroup>\n    <PackageVersion Update=\"Microsoft.IdentityModel.Tokens\" Version=\"8.15.0\" />\n  </ItemGroup>\n</Project>\n");
        var policy = new PackagePolicy { Pinned = new() { ["Microsoft.IdentityModel.Tokens"] = "7.1.2" } };

        PackageVersions.Hold(before, next, policy, majorUpgrade: false);

        File.ReadAllText(Path.Combine(next, "src/package-versions/notify-email.props")).ShouldContain("Update=\"Microsoft.IdentityModel.Tokens\" Version=\"7.1.2\"");
    }

    [Test]
    public void ANewFlagsFile_TakesTheVersionsItsPackagesNeed()
    {
        var before = Folders.NewTemp("new-flag-before");
        var next = Folders.NewTemp("new-flag-next");
        Put(before, Central, Props(("Microsoft.IdentityModel.Tokens", "7.7.3"), ("System.IdentityModel.Tokens.Jwt", "7.7.3")));
        Put(next, Central, Props(("Microsoft.IdentityModel.Tokens", "7.7.3"), ("System.IdentityModel.Tokens.Jwt", "7.7.3")));
        Put(next, "src/package-versions/notify-email.props",
            "<Project>\n  <ItemGroup>\n    <PackageVersion Update=\"Microsoft.IdentityModel.Tokens\" Version=\"8.15.0\" />\n    <PackageVersion Update=\"System.IdentityModel.Tokens.Jwt\" Version=\"8.15.0\" />\n  </ItemGroup>\n</Project>\n");

        PackageVersions.Hold(before, next, new PackagePolicy(), majorUpgrade: false);

        var versions = PackageVersions.Read(File.ReadAllText(Path.Combine(next, "src/package-versions/notify-email.props")));
        versions["Microsoft.IdentityModel.Tokens"].ShouldBe("8.15.0");
        versions["System.IdentityModel.Tokens.Jwt"].ShouldBe("8.15.0");
    }

    [TestCase(PackagePolicy.Patch, false, "2.3.0", "2.3.5", "2.3.5")]
    [TestCase(PackagePolicy.Patch, false, "2.3.0", "2.4.0", "2.3.0")]
    [TestCase(PackagePolicy.Minor, false, "2.3.0", "2.4.0", "2.4.0")]
    [TestCase(PackagePolicy.Minor, false, "2.3.0", "3.0.0", "2.3.0")]
    [TestCase(PackagePolicy.None, false, "2.3.0", "2.3.5", "2.3.0")]
    [TestCase(PackagePolicy.Minor, true, "2.3.0", "2.4.0", "2.3.0")]
    public void AMovedIncludePackage_InANewFlagsFile_HonorsPolicyAndPins(
        string updates, bool pinned, string had, string brought, string expected)
    {
        var before = Folders.NewTemp("moved-include-before");
        var next = Folders.NewTemp("moved-include-next");
        Put(before, Central, Props(("Yarp.ReverseProxy", had)));
        Put(next, Central, Props());
        Put(next, "src/package-versions/api-gateway.props",
            $"<Project>\n  <ItemGroup>\n    <PackageVersion Include=\"Yarp.ReverseProxy\" Version=\"{brought}\" />\n  </ItemGroup>\n</Project>\n");
        var policy = new PackagePolicy
        {
            Updates = updates,
            Pinned = pinned ? new() { ["Yarp.ReverseProxy"] = had } : [],
        };

        PackageVersions.Hold(before, next, policy, majorUpgrade: false);

        PackageVersions.Read(File.ReadAllText(Path.Combine(next, "src/package-versions/api-gateway.props")))["Yarp.ReverseProxy"]
            .ShouldBe(expected);
    }

    [TestCase(false, "8.15.0")]
    [TestCase(true, "7.7.3")]
    public void ANewUpdateOverride_InANewFlagsFile_TakesTheFlagsVersion_UnlessExplicitlyPinned(bool pinned, string expected)
    {
        var before = Folders.NewTemp("new-update-before");
        var next = Folders.NewTemp("new-update-next");
        Put(before, Central, Props(("Microsoft.IdentityModel.Tokens", "7.7.3")));
        Put(next, Central, Props(("Microsoft.IdentityModel.Tokens", "7.7.3")));
        Put(next, "src/package-versions/notify-email.props",
            "<Project>\n  <ItemGroup>\n    <PackageVersion Update=\"Microsoft.IdentityModel.Tokens\" Version=\"8.15.0\" />\n  </ItemGroup>\n</Project>\n");
        var policy = new PackagePolicy
        {
            Updates = PackagePolicy.None,
            Pinned = pinned ? new() { ["Microsoft.IdentityModel.Tokens"] = "7.7.3" } : [],
        };

        PackageVersions.Hold(before, next, policy, majorUpgrade: false);

        PackageVersions.Read(File.ReadAllText(Path.Combine(next, "src/package-versions/notify-email.props")))["Microsoft.IdentityModel.Tokens"]
            .ShouldBe(expected);
    }

    [Test]
    public void APin_MatchesThePackageInAnyCase_AndAPinOfNoPackageOfTheTemplateIsReported()
    {
        var before = Folders.NewTemp("p-base");
        var after = Folders.NewTemp("p-next");
        Put(before, Central, Props(("Npgsql", "8.0.4")));
        Put(after, Central, Props(("Npgsql", "8.0.11")));
        var policy = new PackagePolicy { Pinned = new() { ["npgsql"] = "8.0.4", ["Npgslq"] = "1.0.0" } };

        var lines = PackageVersions.Hold(before, after, policy, majorUpgrade: false);

        PackageVersions.Read(File.ReadAllText(Path.Combine(after, Central)))["Npgsql"].ShouldBe("8.0.4");
        lines.ShouldContain("Npgslq: pinned on 1.0.0, not among the template's packages");
    }

    /// <summary>
    /// ADR-009, "Ignoring on upgrade": a path the rules hold is no file the upgrade writes, a version file among them -
    /// the policy of the solution never runs over a props the team keeps out of the upgrade's reach.
    /// </summary>
    [Test]
    public void AHeldVersionFile_IsNotWritten_AndThePolicyLeavesItAsTheTeamHasIt()
    {
        var before = Folders.NewTemp("held-props-before");
        var next = Folders.NewTemp("held-props-next");
        Put(before, Central, Props(("Npgsql", "8.0.4")));
        Put(next, Central, Props(("Npgsql", "8.0.11")));
        var asWritten = File.ReadAllText(Path.Combine(next, Central));

        PackageVersions.Hold(before, next, new PackagePolicy { Pinned = new() { ["Npgsql"] = "8.0.4" } }, majorUpgrade: false,
            held: new HashSet<string> { Central });

        File.ReadAllText(Path.Combine(next, Central)).ShouldBe(asWritten, customMessage: "the file the rules hold keeps the text the template gave it, as the upgrade writes no line of a held file");
    }

    /// <summary>
    /// A path the rules hold takes no line from the keep either: the upgrade writes no line of a held file, whatever
    /// the step that would write it.
    /// </summary>
    [Test]
    public void AHeldCentralFile_TakesNoKeptVersion_FromTheKeep()
    {
        var before = Folders.NewTemp("keep-held-before");
        var tree = Folders.NewTemp("keep-held-tree");
        Put(before, Central, Props(("Polly", "8.0.0")));
        Put(tree, Central, Props());
        Put(tree, "src/services/ST.Demo.Orders/ST.Demo.Orders.Application/ST.Demo.Orders.Application.csproj",
            "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"Polly\" />\n  </ItemGroup>\n</Project>\n");
        var asWritten = File.ReadAllText(Path.Combine(tree, Central));

        PackageVersions.KeepReferenced(tree, before, tree, held: new HashSet<string> { Central });

        File.ReadAllText(Path.Combine(tree, Central)).ShouldBe(asWritten);
    }

    [Test]
    public void AVersion_IsGivenOnlyTheParametersItHas()
    {
        var args = TemplateArgs.Parse(["-N", "ST", "--Agent", "none", "--Storage", "true", "--MongoDB", "true"]);

        args.ForVersion("2.0.0").ToArgs().ShouldBe(["--NamespaceRoot", "ST"]);
        args.ForVersion("2.7.0").ToArgs().ShouldBe(["--NamespaceRoot", "ST", "--Agent", "none", "--Storage", "true"]);
        args.ForVersion(TemplateSource.SourcesVersion).ToArgs().Count.ShouldBe(8);
    }

    /// <summary>
    /// The long names are the template's own: a release before 3.0 names them in PascalCase, 3.0 and its sources in
    /// lower case. The same arguments go to both, and each template is given the name it knows.
    /// </summary>
    [Test]
    public void TheLongNames_AreLowerCaseSinceThree_AndPascalCaseBeforeIt()
    {
        var args = TemplateArgs.Parse(["-N", "ST", "--ApiGateway", "true", "--FeatureFlags", "true"]).ForVersion(TemplateSource.SourcesVersion);

        args.ToArgs("2.9.0").ShouldBe(["--NamespaceRoot", "ST", "--ApiGateway", "true", "--FeatureFlags", "true"]);
        args.ToArgs("3.0.0").ShouldBe(["--namespace-root", "ST", "--api-gateway", "true", "--feature-flags", "true"]);
        args.ToArgs(TemplateSource.SourcesVersion).ShouldBe(args.ToArgs("3.0.0"));
        args.ToArgs().ShouldBe(args.ToArgs("2.9.0"), "with no version the names stand as the manifest keeps them");
    }

    /// <summary>
    /// Two lists give the long names: the tool's, for what it passes to a template, and <c>dotnetcli.host.json</c>,
    /// for what <c>dotnet new</c> accepts. A name in one and not the other leaves a parameter the tool cannot pass
    /// or a person cannot write, so both are read and compared here.
    /// </summary>
    [Test]
    public void EveryParameterOfTheTemplate_IsNamedInLowerCase_ByTheToolAndByTheHost()
    {
        var config = Path.Combine(RepositoryRoot(), "template", ".template.config");
        var template = JsonNode.Parse(File.ReadAllText(Path.Combine(config, "template.json")))!;
        var host = JsonNode.Parse(File.ReadAllText(Path.Combine(config, "dotnetcli.host.json")))!;

        var parameters = template["symbols"]!.AsObject()
            .Where(s => s.Value?["type"]?.GetValue<string>() == "parameter")
            .Select(s => s.Key).ToList();
        var hostNames = host["symbolInfo"]!.AsObject().ToDictionary(s => s.Key, s => s.Value?["longName"]?.GetValue<string>());

        parameters.ShouldNotBeEmpty();
        foreach (var parameter in parameters)
        {
            var named = hostNames.GetValueOrDefault(parameter);
            named.ShouldNotBeNullOrWhiteSpace($"{parameter} has no longName in dotnetcli.host.json");
            named.ShouldNotContain("-0", customMessage: "a name splits at a word, not inside a word");
            TemplateVersions.LowerCaseNameOf(parameter).ShouldBe(named, $"{parameter} is named one way by the tool and another by the host");
        }
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (Directory.Exists(Path.Combine(folder.FullName, "template", ".template.config")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("The template's sources are not above the tests' folder.");
    }

    [TestCase("1.0.0")]
    [TestCase("2.0.0")]
    [TestCase("2.6.0")]
    public void AReleaseBeforeNuGet_IsDescribedAndUpgraded_FromItsTag(string version)
    {
        TemplateVersions.WhyNotDescribed(version, "2.9.0", onSources: false).ShouldBeNull();
        TemplateVersions.WhyNotUpgraded(version, "2.9.0", onSources: false).ShouldBeNull();
        TemplateVersions.IsPublished(version).ShouldBeFalse();
        TemplateVersions.IsPublished("2.6.1").ShouldBeTrue();
        TemplateVersions.IsPublished(TemplateSource.SourcesVersion).ShouldBeFalse();
    }

    [Test]
    public void TheReleaseToGoTo_IsNewerThanTheSolution_AndNotNewerThanTheTool()
    {
        TemplateVersions.WhyNotTarget("1.0.0", "2.0.0", "2.9.0", onSources: false).ShouldBeNull();
        TemplateVersions.WhyNotTarget("2.3.0", "2.1.0", "2.9.0", onSources: false)!.ShouldContain("not older than 2.1.0");
        TemplateVersions.WhyNotTarget("2.3.0", "3.0.0", "2.9.0", onSources: false)!.ShouldContain("newer than dotskit 2.9.0");
        TemplateVersions.WhyNotTarget("2.3.0", "3.0.0", "2.9.0", onSources: true).ShouldBeNull();
        TemplateVersions.WhyNotTarget("2.3.0", TemplateSource.SourcesVersion, "2.9.0", onSources: true)!.ShouldContain("not a release");
        TemplateVersions.WhyNotTarget("2.1.0", "2.3", "2.9.0", onSources: false)!.ShouldContain("not a release");
    }

    [Test]
    public void AnUpgrade_NeverTakesASolutionBack_WhateverItWasMadeFrom()
    {
        // The same release, an older one, and an older pre-release of the solution's own minor.
        TemplateVersions.WhyNotTarget("2.7.0", "2.7.0", "2.9.0", onSources: false)!.ShouldContain("not older than");
        TemplateVersions.WhyNotTarget("2.7.0", "2.6.1", "2.9.0", onSources: false)!.ShouldContain("not older than");
        TemplateVersions.WhyNotTarget("2.7.0", "2.7.0-rc.1", "2.9.0", onSources: false)!.ShouldContain("not older than");
        // Made from the sources, which are newer than any release: --to would take it back, on sources too.
        foreach (var onSources in new[] { false, true })
        {
            var why = TemplateVersions.WhyNotTarget(TemplateSource.SourcesVersion, "2.0.0", "2.9.0", onSources)!;
            why.ShouldContain("would take it back");
            why.ShouldContain("--template-version");
        }
    }

    [TestCase("2.9.0-rc.1", true)]
    [TestCase("2.9.0", true)]
    [TestCase("source", true)]
    [TestCase("2.9", false)]
    [TestCase("2.9.0-", false)]
    [TestCase("2.9.0-rc/../x", false)]
    [TestCase("2.9.0\n", false)]
    [TestCase("[2.9.0,)", false)]
    [TestCase("2.9.*", false)]
    public void AVersion_IsThreeNumbersAndALabel_OrTheSources(string version, bool valid)
    {
        TemplateVersions.IsVersion(version).ShouldBe(valid);
        if (!valid)
        {
            TemplateVersions.WhyNotDescribed(version, "2.9.0", onSources: false).ShouldNotBeNull();
            TemplateVersions.WhyNotTarget("2.7.0", version, "2.9.0", onSources: false).ShouldNotBeNull();
        }
    }

    [Test]
    public void TheReleaseToGoTo_IsAnOptionOfUpgradeOnly()
    {
        Options.Parse("upgrade", ["--to", "2.3.0", "--yes"]).To.ShouldBe("2.3.0");
        Should.Throw<ArgumentException>(() => Options.Parse("init", ["--to", "2.3.0"])).Message.ShouldContain("option of dotskit upgrade");
        Should.Throw<ArgumentException>(() => Options.Parse("upgrade", ["--to"])).Message.ShouldContain("needs a value");
    }

    [Test]
    public void ASolutionMajorsBehind_IsTaken_NotSentThroughEachMajor()
    {
        // Any earlier base is taken: the majors between are the tool's to walk, not a person's to install one by one.
        TemplateVersions.WhyNotUpgraded("2.6.1", "4.0.0", onSources: false).ShouldBeNull();
    }

    [Test]
    public void APackageNewToTheSolution_ComesAsTheTemplateHasIt()
    {
        new PackagePolicy { Updates = PackagePolicy.None }.Decide("MongoDB.Driver", null, "3.12.0", false).Version.ShouldBe("3.12.0");
    }

    [Test]
    public void TheVersionsHeldBack_AreWrittenIntoTheTemplatesSide_SoTheirLinesDoNotConflict()
    {
        var before = Folders.NewTemp("p-base");
        var after = Folders.NewTemp("p-next");
        Put(before, Central, Props(("Npgsql", "8.0.4"), ("Serilog", "4.0.0")));
        Put(after, Central, Props(("Npgsql", "8.0.11"), ("Serilog", "5.0.0")));

        var lines = PackageVersions.Hold(before, after, new PackagePolicy { Pinned = new() { ["Npgsql"] = "8.0.4" } }, majorUpgrade: false);

        PackageVersions.Read(File.ReadAllText(Path.Combine(after, Central))).ShouldBe(new Dictionary<string, string> { ["Npgsql"] = "8.0.4", ["Serilog"] = "4.0.0" });
        lines.ShouldBe([
            "Npgsql: pinned on 8.0.4, the template brings 8.0.11",
            "Serilog: held on 4.0.0 by packages.updates \"minor\", the template brings 5.0.0",
        ]);
    }

    [Test]
    public void AnUnknownPolicy_IsRefusedWhenTheManifestIsRead()
    {
        const string manifest = """{ "template": "2.8.0", "solution": [], "services": [["--ServiceNameOrCustom", "Orders"]], "packages": { "updates": "major" } }""";

        Should.Throw<InvalidOperationException>(() => Manifest.Parse(manifest)).Message.ShouldContain("packages.updates");
    }

    [Test]
    public void TheManifest_ExplainsItsFieldsInPlace_AndReadsBackTheSame()
    {
        var manifest = new Manifest { Template = "2.8.0", Solution = [], Services = [["--ServiceNameOrCustom", "Orders"]] };

        var text = manifest.Serialize();

        text.ShouldContain("\"_comment_template\"");
        text.ShouldContain("\"_comment_pinned\"");
        Manifest.Parse(text).Serialize().ShouldBe(text);
    }

    [Test]
    public void GitsRenames_AreReadFromItsNameStatusOutput()
    {
        // As git writes it: a removal and a change name one path, a rename two.
        var output = "D\0C:/t/base/b.cs\0M\0C:/t/base/a.cs\0R087\0C:/t/base/src/common/X.cs\0C:/t/next/src/capabilities/X.cs\0";

        GitRenames.Parse(output, "C:/t/base", "C:/t/next").ShouldBe(new Dictionary<string, string> { ["src/capabilities/X.cs"] = "src/common/X.cs" });
    }

    [Test]
    public void AMoveGitPairsAcrossTwoServices_IsTakenToTheSameMoveInsideTheOldPathsService()
    {
        // Both services moved Stabs/ to Stubs/; git paired Orders' old file with Billing's new one.
        const string orders = "src/services/ST.Demo.Orders/ST.Demo.Orders.Tests/Misc/";
        const string billing = "src/services/ST.Demo.Billing/ST.Demo.Billing.Tests/Misc/";
        var renames = new Dictionary<string, string>
        {
            [billing + "Stubs/UserContextMock.cs"] = orders + "Stabs/UserContextMock.cs",
            ["src/common/Web/Swagger.cs"] = orders + "Setup/Swagger.cs",
            [billing + "Stubs/Lost.cs"] = orders + "Stabs/Lost.cs",
        };
        string[] files = [orders + "Stubs/UserContextMock.cs", billing + "Stubs/UserContextMock.cs", "src/common/Web/Swagger.cs"];

        GitRenames.WithinServices(renames, files.Contains).ShouldBe(new Dictionary<string, string>
        {
            [orders + "Stubs/UserContextMock.cs"] = orders + "Stabs/UserContextMock.cs",
            ["src/common/Web/Swagger.cs"] = orders + "Setup/Swagger.cs",
        }, ignoreOrder: true);
    }

    [Test]
    public void TheBuildsErrors_AreListedOncePerProject()
    {
        const string output = """
            C:\s\src\Orders.API\Program.cs(3,1): error CS0246: The type 'Foo' could not be found [C:\s\src\Orders.API\Orders.API.csproj]
            C:\s\src\Orders.API\Program.cs(3,1): error CS0246: The type 'Foo' could not be found [C:\s\src\Orders.API\Orders.API.csproj]
            C:\s\src\Common\Common.csproj : error NU1015: The following PackageReference item(s) do not have a version specified: Npgsql [C:\s\src\All.sln]
            """;

        BuildErrors.ByProject(output).ShouldBe([
            "  Common",
            "    Common.csproj: NU1015 The following PackageReference item(s) do not have a version specified: Npgsql",
            "  Orders.API",
            "    Program.cs: CS0246 The type 'Foo' could not be found",
        ]);
    }

    [Test]
    public void TheGuide_NamesTheMinorVersionsCrossed_AndTheUpgradingPageOfTheBranchTheTargetIsOn()
    {
        UpgradeGuide.Of("1.0.0", "2.8.0").ShouldBe(
            "What a solution may have to change by hand, from v1.0 to v2.8: the sections for these versions of "
            + "https://github.com/sawking-tech/DotNetSolutionKit/blob/master/docs/getting-started/upgrading.md");
        UpgradeGuide.Of("2.8.0", "2.9.0-rc").ShouldEndWith("/blob/dev/docs/getting-started/upgrading.md");
        UpgradeGuide.Of("2.8.0", TemplateSource.SourcesVersion).ShouldContain($"to {TemplateSource.SourcesVersion}: ");
    }

    [TestCase("2.9.1", "3.0.0", null, true)]
    [TestCase("3.0.0", "3.1.0", null, false)]
    [TestCase("3.0.0", TemplateSource.SourcesVersion, 4, true)]
    [TestCase("4.0.0-alpha", TemplateSource.SourcesVersion, 4, false)]
    [TestCase(TemplateSource.SourcesVersion, TemplateSource.SourcesVersion, 4, false)]
    public void IsMajorStep_DetectsMajorBoundary_IncludingSources(string from, string to, int? sourcesMajor, bool expected) =>
        TemplateVersions.IsMajorStep(from, to, sourcesMajor).ShouldBe(expected);

    [TestCase("2.9.1", "SawKing.DotNetSolutionKit", null)]
    [TestCase("3.0.0", "SawKing.DotsKit.Template", "SawKing.DotNetSolutionKit")]
    [TestCase("4.0.0-alpha", "SawKing.DotsKit.Template", null)]
    public void PackageId_AndBridgeIdOf_FollowMajorBridge(string version, string expectedId, string? expectedLegacy)
    {
        TemplateVersions.PackageIdOf(version).ShouldBe(expectedId);
        TemplateVersions.BridgeIdOf(version).ShouldBe(expectedLegacy);
    }

    [Test]
    public void In_WithTargetTreePartMap_PlacesLegacyCapabilitiesReadmeWithoutThrowing()
    {
        string[] currentFiles =
        [
            "Directory.Build.props",
            "src/capabilities/README.md",
            "src/services/ST.Demo.Orders/ST.Demo.Orders/ST.Demo.Orders.csproj",
        ];
        string[] targetFiles =
        [
            .. currentFiles,
            "src/capabilities/ST.Demo.Capabilities.Persistence/ST.Demo.Capabilities.Persistence.Postgres/ST.Demo.Capabilities.Persistence.Postgres.csproj",
        ];
        var unionMap = PartMap.Of(currentFiles.Concat(targetFiles));

        var parts = UpgradeParts.In(currentFiles, knownWide: p => p == "Directory.Build.props", map: unionMap);

        parts.ShouldContain("capabilities");
        parts.ShouldContain(UpgradeParts.Shared);
    }
}
