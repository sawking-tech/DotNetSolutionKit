using DotsKit.Merging;

namespace DotsKit.Tests.Merging;

/// <summary>The union of the template's style and the team's, with no formatter and no files.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class StyleUnionTests
{
    private const string Template = "root = true\n\n[*.cs]\nindent_size = 4\ncsharp_prefer_braces = true\n";

    [Test]
    public void Should_KeepTheTemplateRules_When_TheTeamHasNoFile() =>
        StyleUnion.Of(Template, null).ShouldBe(Template);

    [Test]
    public void Should_PutTheTeamsRules_AfterTheTemplates() =>
        StyleUnion.Of(Template, "root = true\n[*.cs]\nindent_size = 2\n")
            .ShouldBe("root = true\n\n[*.cs]\nindent_size = 4\ncsharp_prefer_braces = true\n\n[*.cs]\nindent_size = 2\n");

    [Test]
    public void Should_StateTheRootOnce_When_TheTeamStatesItToo() =>
        StyleUnion.Of(Template, "root = true\n[*.cs]\nindent_size = 2\n").Split("root").Length.ShouldBe(2);

    [Test]
    public void Should_KeepTheTeamsComments() =>
        StyleUnion.Of(Template, "# our style\n[*.cs]\nindent_size = 2\n").ShouldContain("# our style");

    /// <summary>
    /// The formatter applies a rule at the default threshold - <c>warning</c> and above - and a rule at
    /// <c>suggestion</c> is not applied at all. The union raises the layout rules to <c>warning</c>, whichever side
    /// stated them lower, so the merge settles the layout instead of leaving the two sides to disagree on it.
    /// </summary>
    [Test]
    public void Should_RaiseALayoutRule_ToWarning() =>
        StyleUnion.Of("root = true\n", "[*.cs]\ndotnet_diagnostic.IDE0005.severity = suggestion\n")
            .ShouldContain("dotnet_diagnostic.IDE0005.severity = warning");

    [Test]
    public void Should_RaiseTheLayoutRule_OfTheTemplateToo() =>
        StyleUnion.Of("root = true\n[*.cs]\ndotnet_diagnostic.IDE0011.severity = suggestion\n", null)
            .ShouldContain("dotnet_diagnostic.IDE0011.severity = warning");

    /// <summary>
    /// A team's rule that already applies at <c>warning</c> or <c>error</c> stays as it is: it is the team's word on
    /// its own code, and the union is no place to lower it.
    /// </summary>
    [Test]
    public void Should_KeepATeamRule_ThatAlreadyApplies() =>
        StyleUnion.Of("root = true\n", "[*.cs]\ndotnet_diagnostic.CA2007.severity = error\n")
            .ShouldContain("dotnet_diagnostic.CA2007.severity = error");

    /// <summary>
    /// A team's rule below the threshold that the tool does not know is left out: it would be the last word on a rule
    /// the merge does not read, and the union is the tool's file, not a copy of the team's.
    /// </summary>
    [Test]
    public void Should_LeaveOutAProposedRule_TheToolDoesNotKnow() =>
        StyleUnion.Of("root = true\n", "[*.cs]\ndotnet_diagnostic.SOME9001.severity = suggestion\n")
            .ShouldNotContain("SOME9001");

    /// <summary>
    /// An option that takes a list of values - `all`, `before_and_after` - accepts no `:severity` suffix: appending one
    /// gives a value the formatter cannot read, and the invalid line, being later, overrides the template's valid one.
    /// </summary>
    [Test]
    public void Should_NotAppendASeverity_ToAValueWithoutOne()
    {
        var union = StyleUnion.Of(Template, "csharp_new_line_before_open_brace = none\n");

        union.ShouldContain("csharp_new_line_before_open_brace = none\n");
        union.ShouldNotContain("none:warning");
    }

    [Test]
    public void Should_LeaveARuleWithoutASeverity_AsItIs() =>
        StyleUnion.Of(Template, "indent_size = 2\n").ShouldContain("indent_size = 2\n");

    [Test]
    public void Should_EndTheFile_WithOneLineEnd() =>
        StyleUnion.Of(Template, "[*.cs]\nindent_size = 2").ShouldEndWith("indent_size = 2\n");

    [Test]
    public void Should_ReadTheTeamsFileWithCrLfAsLf() =>
        StyleUnion.Of(Template, "root = true\r\n[*.cs]\r\nindent_size = 2\r\n").ShouldNotContain("\r");

    [Test]
    public void Should_GiveTheTemplateAlone_When_TheTeamFileIsBlank() =>
        StyleUnion.Of(Template, "  \n\n").ShouldBe(Template.Replace("\r", ""));

    [TestCase("ROOT = true\n[*.cs]\nindent_size = 2\n", false)]
    [TestCase("root_namespace = Demo\n[*.cs]\nindent_size = 2\n", true)]
    public void Should_DropOnlyTheRootDirective_CaseInsensitively_AndKeepKeysStartingWithRoot(string team, bool shouldContainRootNamespace)
    {
        var union = StyleUnion.Of(Template, team);

        union.ShouldNotContain("ROOT = true", Case.Sensitive);
        if (shouldContainRootNamespace)
        {
            union.ShouldContain("root_namespace = Demo");
        }
    }

    [TestCase("dotnet_diagnostic.IDE0011.severity = Suggestion", "dotnet_diagnostic.IDE0011.severity = warning")]
    [TestCase("dotnet_diagnostic.IDE0005.severity = none", "dotnet_diagnostic.IDE0005.severity = warning")]
    public void Should_RaiseLayoutRuleSeverity_CaseInsensitively_OnlyOnTheValueSide(string teamRule, string expected) =>
        StyleUnion.Of("root = true\n", $"[*.cs]\n{teamRule}\n").ShouldContain(expected);
}
