using DotsKit.Merging;

namespace DotsKit.Tests.Merging;

/// <summary>The XML merge of a project file: the references and the InternalsVisibleTo of both sides, settled by key.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class ProjectXmlMergeTests
{
    private const string Base = """
        <Project Sdk="Microsoft.NET.Sdk">
          <ItemGroup>
            <ProjectReference Include="..\A\A.csproj" />
            <ProjectReference Include="..\B\B.csproj" />
          </ItemGroup>
          <ItemGroup>
            <AssemblyAttribute Include="System.Runtime.CompilerServices.InternalsVisibleTo">
              <_Parameter1>ST.Product.Common.Tests</_Parameter1>
            </AssemblyAttribute>
          </ItemGroup>
        </Project>
        """;

    [Test]
    public void AReferenceTheTemplateAdded_Joins()
    {
        var template = Base.Replace("</ItemGroup>\n  <ItemGroup>",
            "<ProjectReference Include=\"..\\C\\C.csproj\" />\n  </ItemGroup>\n  <ItemGroup>");

        var merged = ProjectXmlMerge.Of(Base, Base, template, out var conflicts);

        merged.ShouldNotBeNull();
        conflicts.ShouldBe(0);
        merged.ShouldContain("C.csproj");
    }

    [Test]
    public void AReferenceTheTemplateRemoved_Leaves()
    {
        var template = Base.Replace("    <ProjectReference Include=\"..\\B\\B.csproj\" />\n", "");

        var merged = ProjectXmlMerge.Of(Base, Base, template, out var conflicts);

        merged.ShouldNotBeNull();
        conflicts.ShouldBe(0);
        merged.ShouldNotContain("B.csproj");
    }

    [Test]
    public void AnInternalsVisibleToTheTemplateAdded_Joins()
    {
        var template = Base.Replace("    </AssemblyAttribute>",
            """
                </AssemblyAttribute>
                <AssemblyAttribute Include="System.Runtime.CompilerServices.InternalsVisibleTo">
                  <_Parameter1>ST.Product.Capabilities.Messaging.RabbitMQ</_Parameter1>
                </AssemblyAttribute>
            """);

        var merged = ProjectXmlMerge.Of(Base, Base, template, out var conflicts);

        merged.ShouldNotBeNull();
        conflicts.ShouldBe(0);
        merged.ShouldContain("ST.Product.Capabilities.Messaging.RabbitMQ");
        merged.ShouldContain("ST.Product.Common.Tests");
    }

    [Test]
    public void AnInternalsVisibleToTheTemplateRemoved_Leaves()
    {
        var template = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <ProjectReference Include="..\A\A.csproj" />
                <ProjectReference Include="..\B\B.csproj" />
              </ItemGroup>
            </Project>
            """;

        var merged = ProjectXmlMerge.Of(Base, Base, template, out var conflicts);

        merged.ShouldNotBeNull();
        conflicts.ShouldBe(0);
        merged.ShouldNotContain("InternalsVisibleTo");
    }

    [Test]
    public void AnInternalsVisibleToBothChangedDifferently_IsAConflict()
    {
        var withKey = Base.Replace("<_Parameter1>ST.Product.Common.Tests</_Parameter1>",
            "<_Parameter1>ST.Product.Common.Tests</_Parameter1><_Parameter2>full</_Parameter2>");
        var solution = withKey.Replace("<_Parameter2>full</_Parameter2>", "<_Parameter2>public</_Parameter2>");
        var template = withKey.Replace("<_Parameter2>full</_Parameter2>", "<_Parameter2>internal</_Parameter2>");

        var merged = ProjectXmlMerge.Of(solution, withKey, template, out var conflicts);

        merged.ShouldBeNull();
        conflicts.ShouldBe(1);
    }

    [Test]
    public void APermutationOfReferences_IsNoChange()
    {
        var permuted = Base.Replace(
            """
                <ProjectReference Include="..\A\A.csproj" />
                <ProjectReference Include="..\B\B.csproj" />
            """,
            """
                <ProjectReference Include="..\B\B.csproj" />
                <ProjectReference Include="..\A\A.csproj" />
            """);

        var merged = ProjectXmlMerge.Of(Base, Base, permuted, out var conflicts);

        merged.ShouldNotBeNull();
        conflicts.ShouldBe(0);
        merged.ShouldContain("A.csproj");
        merged.ShouldContain("B.csproj");
    }

    [Test]
    public void AReferenceBothChangedDifferently_IsAConflict()
    {
        var withCondition = Base.Replace("<ProjectReference Include=\"..\\A\\A.csproj\" />",
            "<ProjectReference Include=\"..\\A\\A.csproj\" Condition=\"'$(Configuration)' == 'Debug'\" />");
        var solution = withCondition.Replace("== 'Debug'", "== 'Release'");
        var template = withCondition.Replace("== 'Debug'", "== 'Staging'");

        var merged = ProjectXmlMerge.Of(solution, withCondition, template, out var conflicts);

        merged.ShouldBeNull();
        conflicts.ShouldBe(1);
    }

    [Test]
    public void XmlThatDoesNotParse_IsNoMerge()
    {
        var merged = ProjectXmlMerge.Of("<Project>", Base, Base, out _);

        merged.ShouldBeNull();
    }

    /// <summary>
    /// The XML merge settles the references and the assembly attributes alone: a template change anywhere else - a
    /// property the team also changed - is the line merge's to read, and its conflict stays.
    /// </summary>
    [Test]
    public void AChangeOutsideTheKnownKinds_IsNoMerge()
    {
        const string project = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>";
        var solution = project.Replace("net8.0", "net8.0\"><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup><PropertyGroup><_>");
        var template = project.Replace("net8.0", "net8.0\"><LangVersion>latest</LangVersion></PropertyGroup><PropertyGroup><_>");

        var merged = ProjectXmlMerge.Of(solution, project, template, out _);

        merged.ShouldBeNull();
    }

    [Test]
    public void ACommentBesideAReferenceTheTemplateKept_IsNoChange()
    {
        // The template permutes two references and writes a TODO beside them, as 3.0 does to the kernel's references
        // to the capabilities it carved out: the comment travels with the block, and its presence alone is no change.
        var template = Base.Replace(
            """
                <ProjectReference Include="..\A\A.csproj" />
                <ProjectReference Include="..\B\B.csproj" />
            """,
            """
                <!-- TODO(#228): the kernel takes the contracts from the capability. -->
                <ProjectReference Include="..\B\B.csproj" />
                <ProjectReference Include="..\A\A.csproj" />
                <!-- The handlers live elsewhere; either the ADR names it mandatory or it moves out. -->
            """);

        var merged = ProjectXmlMerge.Of(Base, Base, template, out var conflicts);

        merged.ShouldNotBeNull();
        conflicts.ShouldBe(0);
        merged.ShouldContain("A.csproj");
        merged.ShouldContain("B.csproj");
    }

    [Test]
    public void AnUpdatedReferenceFromTheTemplate_ReplacesTheExistingElement()
    {
        var baseXml = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Serilog" />
              </ItemGroup>
            </Project>
            """;
        var templateXml = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Serilog" PrivateAssets="all" />
              </ItemGroup>
            </Project>
            """;

        var merged = ProjectXmlMerge.Of(baseXml, baseXml, templateXml, out var conflicts);

        merged.ShouldNotBeNull();
        conflicts.ShouldBe(0);
        merged.ShouldContain("PrivateAssets=\"all\"");
    }

    [Test]
    public void AFirstReferenceOfAKind_CreatesAnItemGroupWhenNoneExisted()
    {
        var baseXml = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>";
        var templateXml = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Shouldly" />
              </ItemGroup>
            </Project>
            """;

        var merged = ProjectXmlMerge.Of(baseXml, baseXml, templateXml, out var conflicts);

        merged.ShouldNotBeNull();
        conflicts.ShouldBe(0);
        merged.ShouldContain("Shouldly");
    }

    [Test]
    public void ForwardAndBackSlashProjectReference_DoesNotDuplicate()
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
        (merged.Split("A.csproj").Length - 1).ShouldBe(1);
    }
}
