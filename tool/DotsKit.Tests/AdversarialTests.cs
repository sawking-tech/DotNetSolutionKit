using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.PackageUpdates;
using DotsKit.Planning;
using DotsKit.Solutions;

namespace DotsKit.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class AdversarialTests
{
    [Test]
    public void Attack1_PartMap_RootLevelCsproj_ShouldNotThrowArgumentOutOfRange()
    {
        var map = PartMap.Of(["RootApp.csproj", "Program.cs"]);
        map.ProjectFolderOf("RootApp.csproj").ShouldNotBeNull();
    }

    [Test]
    public void Attack2_PartReferences_RootLevelCsproj_ShouldNotThrowArgumentOutOfRange()
    {
        var root = Folders.NewTemp("adv-root-csproj");
        File.WriteAllText(Path.Combine(root, "RootApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        var graph = PartReferences.Projects(root, ["RootApp.csproj"]);
        graph.Count.ShouldBe(1);
    }

    [Test]
    public void Attack3_PackageVersions_DuplicatePackageVersion_ShouldNotThrowRawArgumentException()
    {
        const string props = """
            <Project>
              <ItemGroup Condition="'$(TargetFramework)' == 'net8.0'">
                <PackageVersion Include="Serilog" Version="4.0.0" />
              </ItemGroup>
              <ItemGroup Condition="'$(TargetFramework)' == 'net10.0'">
                <PackageVersion Include="Serilog" Version="4.4.0" />
              </ItemGroup>
            </Project>
            """;

        var versions = PackageVersions.Read(props);
        versions["Serilog"].ShouldBe("4.4.0");
    }

    [Test]
    public async Task Attack4_FileTransaction_GuardPlusWrite_MustRollbackToOriginal()
    {
        var root = Folders.NewTemp("adv-tx-guard");
        var file = Path.Combine(root, "All.sln");
        File.WriteAllText(file, "ORIGINAL");

        var tx = new FileTransaction(root);
        tx.Write("All.sln", System.Text.Encoding.UTF8.GetBytes("WRITTEN"));
        tx.Guard("All.sln");

        await Should.ThrowAsync<InvalidOperationException>(() => tx.CommitAsync(() => throw new InvalidOperationException("boom")));

        File.ReadAllText(file).ShouldBe("ORIGINAL");
    }

    [Test]
    public void Attack5_ProjectXmlMerge_ForwardAndBackSlashReference_ShouldNotDuplicate()
    {
        const string baseXml = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <ProjectReference Include="..\A\A.csproj" />
              </ItemGroup>
            </Project>
            """;
        const string solutionXml = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <ProjectReference Include="../A/A.csproj" />
              </ItemGroup>
            </Project>
            """;
        const string templateXml = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <ProjectReference Include="..\A\A.csproj" />
                <ProjectReference Include="..\B\B.csproj" />
              </ItemGroup>
            </Project>
            """;

        var merged = ProjectXmlMerge.Of(solutionXml, baseXml, templateXml, out var conflicts);

        merged.ShouldNotBeNull();
        conflicts.ShouldBe(0);
        // Should contain A.csproj exactly once, not twice.
        (merged.Split("A.csproj").Length - 1).ShouldBe(1);
    }

    [Test]
    public void Attack6_TemplateArgs_PortOutOfTcpRange_ShouldBeRejected()
    {
        Should.Throw<ArgumentException>(() => TemplateArgs.Parse(["--http-port", "99999"]));
        Should.Throw<ArgumentException>(() => TemplateArgs.Parse(["--http-port", "0"]));
    }

    [Test]
    public void Attack7_Options_DuplicateValuedOption_ShouldBeRejected()
    {
        Should.Throw<ArgumentException>(() => Options.Parse("upgrade", ["--part", "Orders", "--part", "Billing"]));
    }

    [Test]
    public async Task Attack8_ProtectedRegistry_NegatedPattern_ShouldNotMatchAsProtected()
    {
        var root = Folders.NewTemp("adv-protected-neg");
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
        var matched = await registry.MatchAsync(root, new GitPatterns(new ProcessRunner()), ["Directory.Build.props", "local.props"], CancellationToken.None);

        matched.ContainsKey("Directory.Build.props").ShouldBeTrue();
        matched.ContainsKey("local.props").ShouldBeFalse("A negated !pattern should unprotect, not protect");
    }

    [Test]
    public void Attack9_PartReferences_TwoProjectsInSameFolder_ShouldNotThrowDuplicateKey()
    {
        var root = Folders.NewTemp("adv-two-csproj");
        var folder = Path.Combine(root, "src", "common", "Shared");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "A.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(folder, "B.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        var graph = PartReferences.Projects(root, ["src/common/Shared/A.csproj", "src/common/Shared/B.csproj"]);
        graph.ContainsKey("src/common/Shared").ShouldBeTrue();
    }
}
