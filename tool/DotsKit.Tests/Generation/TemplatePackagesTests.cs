using DotsKit.Generation;
using DotsKit.Io;

namespace DotsKit.Tests.Generation;

/// <summary>Where the package of a published version comes from: nuget.org by default, the folder of DOTSKIT_TEMPLATE_PACKAGES when set.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class TemplatePackagesTests
{
    private const string PackageId = "SawKing.DotNetSolutionKit";

    [Test]
    public void ANoFolder_GivesNoFile_SoTheCallerTakesItFromNuGet() =>
        TemplatePackages.PackageInFolder(null, PackageId, "2.8.0").ShouldBeNull();

    [Test]
    public void AFolderWithThePackage_GivesTheNupkg()
    {
        var folder = Folders.NewTemp("packages");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, $"{PackageId}.2.8.0.nupkg"), "");

        TemplatePackages.PackageInFolder(folder, PackageId, "2.8.0").ShouldBe(Path.Combine(folder, $"{PackageId}.2.8.0.nupkg"));
    }

    [Test]
    public void AFolderWithoutThePackage_IsNamedWithTheRemedy()
    {
        var folder = Folders.NewTemp("packages");
        Directory.CreateDirectory(folder);

        var error = Should.Throw<InvalidOperationException>(() => TemplatePackages.PackageInFolder(folder, PackageId, "2.8.0"));
        error.Message.ShouldContain("SawKing.DotNetSolutionKit.2.8.0.nupkg is not in DOTSKIT_TEMPLATE_PACKAGES");
        error.Message.ShouldContain("dotnet pack");
        error.Message.ShouldContain("nuget.org");
    }

    /// <summary>While 3.0 publishes to both ids, the folder's nupkg under the bridge id serves as well.</summary>
    [Test]
    public void AFolderWithThePackageUnderTheBridgeId_GivesTheNupkg()
    {
        var folder = Folders.NewTemp("packages");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "SawKing.DotNetSolutionKit.3.0.0.nupkg"), "");

        TemplatePackages.PackageInFolder(folder, "SawKing.DotsKit.Template", "3.0.0", TemplateVersions.BridgeIdOf("3.0.0"))
            .ShouldBe(Path.Combine(folder, "SawKing.DotNetSolutionKit.3.0.0.nupkg"));
    }
}
