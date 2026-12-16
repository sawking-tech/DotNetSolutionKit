using DotsKit.Io;

namespace DotsKit.Tests;

/// <summary>Removes temporary <c>runs/</c> folders created by <see cref="Folders.NewTemp"/> once the test assembly finishes.</summary>
[SetUpFixture]
internal sealed class TestAssemblyTeardown
{
    [OneTimeTearDown]
    public void RemoveRunFolders() => Folders.RemoveRunFolders();
}
