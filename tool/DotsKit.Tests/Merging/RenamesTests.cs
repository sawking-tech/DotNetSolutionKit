using DotsKit.Merging;

namespace DotsKit.Tests.Merging;

/// <summary>Verifies <see cref="GitRenames.Parse"/> handling of rename, copy, modified, and truncated git -z records.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class RenamesTests
{
    [TestCase("R100\0/base/a.cs\0/next/b.cs\0", "b.cs", "a.cs")]
    [TestCase("M\0/base/m.cs\0R095\0/base/old.cs\0/next/moved.cs\0", "moved.cs", "old.cs")]
    [TestCase("C100\0/base/src.cs\0/next/copy.cs\0R100\0/base/a.cs\0/next/b.cs\0", "b.cs", "a.cs")]
    public void Parse_ExtractsRenames_AndSkipsCopyAndSinglePathEntries(string output, string expectedNew, string expectedOld)
    {
        var renames = GitRenames.Parse(output, "/base", "/next");

        renames.Count.ShouldBe(1);
        renames[expectedNew].ShouldBe(expectedOld);
    }

    [Test]
    public void Parse_DoesNotThrowOnTruncatedRenameRecord()
    {
        var renames = GitRenames.Parse("R100\0/base/only-one.cs\0", "/base", "/next");

        renames.ShouldBeEmpty();
    }
}
