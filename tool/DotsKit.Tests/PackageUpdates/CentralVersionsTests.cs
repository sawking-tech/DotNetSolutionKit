using DotsKit.Io;
using DotsKit.PackageUpdates;
using DotsKit.Solutions;

namespace DotsKit.Tests.PackageUpdates;

/// <summary>A solution on central package management: a version a project still names goes to the central file.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class CentralVersionsTests
{
    private const string Central = "src/Directory.Packages.props";
    private const string Packages = Central;
    private const string Billing = "src/services/ST.Demo.Billing/ST.Demo.Billing.Application/ST.Demo.Billing.Application.csproj";
    private const string Orders = "src/services/ST.Demo.Orders/ST.Demo.Orders.Application/ST.Demo.Orders.Application.csproj";
    private const string Left = "src/services/ST.Demo.Stock/ST.Demo.Stock.Application/ST.Demo.Stock.Application.csproj";
    private const string Managed = "<Project>\n  <PropertyGroup>\n    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>\n  </PropertyGroup>\n";

    private static void Put(string root, string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, path))!);
        File.WriteAllText(Path.Combine(root, path), text);
    }

    private static string Read(string root, string path) => File.ReadAllText(Path.Combine(root, path));

    private static string References(params string[] items) =>
        "<Project>\n  <ItemGroup>\n" + string.Concat(items.Select(i => $"    {i}\n")) + "  </ItemGroup>\n</Project>\n";

    [Test]
    public void AVersionAProjectNames_GoesToTheCentralFile_AnotherOneThereStaysAsAnOverride_AndAProjectInConflictWaits()
    {
        var root = Folders.NewTemp("central");
        Put(root, Central, Managed + "  <ItemGroup>\n    <PackageVersion Include=\"Npgsql\" Version=\"8.0.4\" />\n  </ItemGroup>\n</Project>\n");
        Put(root, Billing, References("<PackageReference Include=\"Scriban\" Version=\"5.10.0\" />", "<PackageReference Include=\"Npgsql\" Version=\"7.0.0\" />"));
        Put(root, Orders, References("<PackageReference Include=\"Scriban\" Version=\"5.12.0\" PrivateAssets=\"all\" />"));
        Put(root, Left, References("<PackageReference Include=\"Polly\" Version=\"8.0.0\" />"));

        var repairs = CentralVersions.Decide(root, new HashSet<string> { Left });
        foreach (var repair in repairs.Cast<CentralizeVersion>())
        {
            CentralVersions.Apply(repair);
        }

        repairs.Count.ShouldBe(3);
        PackageVersions.Read(Read(root, Central)).ShouldBe(new Dictionary<string, string> { ["Npgsql"] = "8.0.4", ["Scriban"] = "5.10.0" });
        // No package changes its version: one the central file has otherwise stays the project's override.
        Read(root, Billing).ShouldContain("<PackageReference Include=\"Scriban\" />");
        Read(root, Billing).ShouldContain("<PackageReference Include=\"Npgsql\" VersionOverride=\"7.0.0\" />");
        Read(root, Orders).ShouldContain("<PackageReference Include=\"Scriban\" VersionOverride=\"5.12.0\" PrivateAssets=\"all\" />");
        Read(root, Left).ShouldContain("Version=\"8.0.0\"");
    }

    [Test]
    public void ACentralFileInConflict_AProjectOutsideSrc_AndAProjectThatOptsOut_AreLeftAsTheyAre()
    {
        var root = Folders.NewTemp("central-left");
        Put(root, Central, Managed + "  <ItemGroup>\n  </ItemGroup>\n</Project>\n");
        Put(root, "tools/Migrator/Migrator.csproj", References("<PackageReference Include=\"Dapper\" Version=\"2.1.0\" />"));
        Put(root, Billing, "<Project>\n  <PropertyGroup>\n    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>\n  </PropertyGroup>\n"
            + "  <ItemGroup>\n    <PackageReference Include=\"Scriban\" Version=\"5.10.0\" />\n  </ItemGroup>\n</Project>\n");
        Put(root, Orders, References("<PackageReference Include=\"Polly\" Version=\"8.0.0\" />"));

        CentralVersions.Decide(root, new HashSet<string>()).Cast<CentralizeVersion>().Select(r => r.Package).ShouldBe(["Polly"]);
        CentralVersions.Decide(root, new HashSet<string> { Central }).ShouldBeEmpty();
    }

    [Test]
    public void AVersionAFlagsFileDeclares_IsNotDeclaredAgain_AndADifferentOneStaysAsAnOverride()
    {
        var root = Folders.NewTemp("central-flag");
        Put(root, Central, Managed + "  <ItemGroup>\n  </ItemGroup>\n  <Import Project=\"package-versions/postgres.props\" />\n</Project>\n");
        Put(root, "src/package-versions/postgres.props", "<Project>\n  <ItemGroup>\n    <PackageVersion Include=\"Npgsql.EntityFrameworkCore.PostgreSQL\" Version=\"8.0.11\" />\n  </ItemGroup>\n</Project>\n");
        Put(root, Billing, References("<PackageReference Include=\"Npgsql.EntityFrameworkCore.PostgreSQL\" Version=\"8.0.11\" />"));
        Put(root, Orders, References("<PackageReference Include=\"Npgsql.EntityFrameworkCore.PostgreSQL\" Version=\"8.0.4\" />"));

        foreach (var repair in CentralVersions.Decide(root, new HashSet<string>()).Cast<CentralizeVersion>())
        {
            CentralVersions.Apply(repair);
        }

        Read(root, Central).ShouldNotContain("Npgsql", Case.Insensitive);
        Read(root, Billing).ShouldContain("<PackageReference Include=\"Npgsql.EntityFrameworkCore.PostgreSQL\" />");
        Read(root, Orders).ShouldContain("<PackageReference Include=\"Npgsql.EntityFrameworkCore.PostgreSQL\" VersionOverride=\"8.0.4\" />");
    }

    [Test]
    public void AFolderThatOptsOutInItsBuildProps_AndAProjectOfAPartNotMergedYet_AreLeftAsTheyAre()
    {
        var root = Folders.NewTemp("central-props");
        Put(root, Central, Managed + "  <ItemGroup>\n  </ItemGroup>\n</Project>\n");
        Put(root, "src/legacy/Directory.Build.props", "<Project>\n  <PropertyGroup>\n    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>\n  </PropertyGroup>\n</Project>\n");
        Put(root, "src/legacy/Old/Old.csproj", References("<PackageReference Include=\"Dapper\" Version=\"1.50.0\" />"));
        Put(root, Billing, References("<PackageReference Include=\"Scriban\" Version=\"5.10.0\" />"));
        Put(root, Orders, References("<PackageReference Include=\"Polly\" Version=\"8.0.0\" />"));

        // A project of a part not merged yet is centralized with the rest: the build runs over the whole solution,
        // and a version left inline there fails it with NU1008.
        CentralVersions.Decide(root, new HashSet<string>()).Cast<CentralizeVersion>().Select(r => r.Package).ShouldBe(["Scriban", "Polly"]);
    }

    [Test]
    public void ASolutionThatDoesNotManageItsVersionsCentrally_IsLeftAsItIs()
    {
        var root = Folders.NewTemp("not-central");
        Put(root, Billing, References("<PackageReference Include=\"Scriban\" Version=\"5.10.0\" />"));

        CentralVersions.Decide(root, new HashSet<string>()).ShouldBeEmpty();
    }

    /// <summary>
    /// MSBuild reads the central file, then the files of package-versions/ by the mask, in the order of their paths, and
    /// a later Update overrides an earlier Include. The reading must be the same on every file system: a plain
    /// enumeration of a folder is not ordered alike on Windows and Linux, and the report of the policy would differ.
    /// </summary>
    [Test]
    public void TheVersionFiles_AreReadInTheOrderMsbuildTakesThem_WhateverTheFileSystemEnumerates()
    {
        var root = Folders.NewTemp("version-order");
        Put(root, Packages, Managed + "  <ItemGroup>\n    <PackageVersion Include=\"Microsoft.IdentityModel.Tokens\" Version=\"7.7.3\" />\n  </ItemGroup>\n  <Import Project=\"package-versions/*.props\" />\n</Project>\n");
        Put(root, "src/package-versions/framework-auth.props", "<Project>\n  <ItemGroup>\n    <PackageVersion Include=\"Microsoft.IdentityModel.Tokens\" Version=\"7.7.3\" />\n  </ItemGroup>\n</Project>\n");
        Put(root, "src/package-versions/notify-email.props", "<Project>\n  <ItemGroup>\n    <PackageVersion Update=\"Microsoft.IdentityModel.Tokens\" Version=\"8.15.0\" />\n  </ItemGroup>\n</Project>\n");

        PackageVersions.All(root)["Microsoft.IdentityModel.Tokens"].ShouldBe("8.15.0", "the later file's Update wins, as MSBuild reads the mask");
    }

    [Test]
    public void PackageVersions_DuplicateConditionalPackageVersion_UsesLastWins()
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

        PackageVersions.Read(props)["Serilog"].ShouldBe("4.4.0");
    }

    [Test]
    public void Apply_WhenCentralFileHasNoItemGroup_CreatesItemGroupAndPreservesVersion()
    {
        var root = Folders.NewTemp("central-no-ig");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        var central = Path.Combine(root, "src", "Directory.Packages.props");
        var project = Path.Combine(root, "src", "App.csproj");
        File.WriteAllText(central, "<Project>\n  <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>\n</Project>\n");
        File.WriteAllText(project, "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Foo\" Version=\"1.2.3\" />\n  </ItemGroup>\n</Project>\n");

        CentralVersions.Apply(new CentralizeVersion(project, "Foo", "1.2.3", central, null)).ShouldBeTrue();

        File.ReadAllText(central).ShouldContain("<PackageVersion Include=\"Foo\" Version=\"1.2.3\" />");
        File.ReadAllText(project).ShouldNotContain("Version=\"1.2.3\"");
    }

    [Test]
    public void Apply_WhenItemGroupIsSingleLine_InsertsInsideItemGroup()
    {
        var root = Folders.NewTemp("central-single-line-ig");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        var central = Path.Combine(root, "src", "Directory.Packages.props");
        var project = Path.Combine(root, "src", "App.csproj");
        File.WriteAllText(central, "<Project>\n  <ItemGroup><PackageVersion Include=\"A\" Version=\"1.0.0\" /></ItemGroup>\n</Project>\n");
        File.WriteAllText(project, "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Foo\" Version=\"2.0.0\" />\n  </ItemGroup>\n</Project>\n");

        CentralVersions.Apply(new CentralizeVersion(project, "Foo", "2.0.0", central, null)).ShouldBeTrue();

        var updated = File.ReadAllText(central);
        var doc = System.Xml.Linq.XDocument.Parse(updated);
        doc.Descendants("ItemGroup").Single().Elements("PackageVersion").Count().ShouldBe(2);
    }

    [Test]
    public void Apply_WhenProjectHasConditionalMultiVersionReferences_UsesVersionOverrideForDifferingVersion()
    {
        var root = Folders.NewTemp("central-multi-ver");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        var central = Path.Combine(root, "src", "Directory.Packages.props");
        var project = Path.Combine(root, "src", "App.csproj");
        File.WriteAllText(central, "<Project>\n  <ItemGroup>\n  </ItemGroup>\n</Project>\n");
        File.WriteAllText(project, """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup Condition="'$(TargetFramework)' == 'net8.0'">
                <PackageReference Include="Foo" Version="8.0.0" />
              </ItemGroup>
              <ItemGroup Condition="'$(TargetFramework)' == 'net10.0'">
                <PackageReference Include="Foo" Version="10.0.0" />
              </ItemGroup>
            </Project>
            """);

        CentralVersions.Apply(new CentralizeVersion(project, "Foo", "8.0.0", central, null)).ShouldBeTrue();

        var updatedProject = File.ReadAllText(project);
        updatedProject.ShouldContain("VersionOverride=\"10.0.0\"");
        updatedProject.ShouldNotContain("Version=\"8.0.0\"");
    }

    [TestCase("1.2.3+build42")]
    [TestCase("[1.0.0, 2.0.0)")]
    public void PackagePolicy_UpdatesNone_HoldsSemVerMetadataAndNuGetRanges(string hadVersion)
    {
        var policy = new PackagePolicy { Updates = PackagePolicy.None };

        var decision = policy.Decide("Serilog", hadVersion, "2.0.0", majorUpgrade: true);

        decision.Version.ShouldBe(hadVersion);
    }
}
