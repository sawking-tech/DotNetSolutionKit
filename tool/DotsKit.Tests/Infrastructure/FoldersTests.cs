using DotsKit.Io;

namespace DotsKit.Tests.Infrastructure;

/// <summary>The sweep of run folders a killed dotskit never cleaned up itself.</summary>
[TestFixture]
internal sealed class FoldersTests
{
    [Test]
    public void RunOfADeadProcess_IsRemoved_RunOfALiveOne_Stays()
    {
        var runs = Folders.NewTemp("runs");
        var dead = Run(runs, "dead", pid: DeadPid());
        var alive = Run(runs, "alive", pid: Environment.ProcessId);
        Directory.SetCreationTimeUtc(dead, DateTime.UtcNow.AddHours(-1));
        Directory.SetCreationTimeUtc(alive, DateTime.UtcNow.AddHours(-1));

        Folders.RemoveStaleRunFolders(runs);

        Directory.Exists(dead).ShouldBeFalse();
        Directory.Exists(alive).ShouldBeTrue();
    }

    [Test]
    public void RunWithoutAPidFile_GoesWhenOld_StaysWhileFresh()
    {
        var runs = Folders.NewTemp("runs");
        var old = Directory.CreateDirectory(Path.Combine(runs, "old")).FullName;
        var fresh = Directory.CreateDirectory(Path.Combine(runs, "fresh")).FullName;
        Directory.SetCreationTimeUtc(old, DateTime.UtcNow.AddHours(-1));

        Folders.RemoveStaleRunFolders(runs);

        Directory.Exists(old).ShouldBeFalse();
        Directory.Exists(fresh).ShouldBeTrue();
    }

    /// <summary>
    /// A run holds a git repository, and git writes its object files read-only. A recursive delete stops at the first
    /// of them, so the folder survived every sweep and every sweep failed again on it: a command paid that walk before
    /// it started, on each run, for good.
    /// </summary>
    [Test]
    public void ARunHoldingGitObjects_WentReadOnly_IsRemovedWhole()
    {
        var runs = Folders.NewTemp("runs");
        var dead = Run(runs, "dead", pid: DeadPid());
        var objects = Directory.CreateDirectory(Path.Combine(dead, ".git", "objects", "9e")).FullName;
        var packed = Path.Combine(objects, "26dfeeb6e641a33dae4961196235bdb965b21b");
        File.WriteAllText(packed, "object");
        File.SetAttributes(packed, FileAttributes.ReadOnly);
        Directory.SetCreationTimeUtc(dead, DateTime.UtcNow.AddHours(-1));

        Folders.RemoveStaleRunFolders(runs);

        Directory.Exists(dead).ShouldBeFalse();
    }

    /// <summary>A pid no live process has: far above what the systems hand out.</summary>
    private static int DeadPid() => int.MaxValue - 1;

    private static string Run(string runs, string name, int pid)
    {
        var run = Directory.CreateDirectory(Path.Combine(runs, name)).FullName;
        File.WriteAllText(Path.Combine(run, "pid"), pid.ToString());
        return run;
    }
}
