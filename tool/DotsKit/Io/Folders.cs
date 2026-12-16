using System.Diagnostics;

namespace DotsKit.Io;

internal static class Folders
{
    /// <summary>The folder of this run: every temporary folder is inside it, and it goes when the run ends.</summary>
    private static readonly string Run = Path.Combine(OwnFolder("runs"), Guid.NewGuid().ToString("N")[..8]);

    /// <summary>Names the process a run folder belongs to, so a sweep tells a live run from an abandoned one.</summary>
    private const string PidFile = "pid";

    /// <summary>How long a run folder without a pid file is left alone: its process may be a moment from writing one.</summary>
    private static readonly TimeSpan UnmarkedGrace = TimeSpan.FromMinutes(10);

    private static int marked;

    /// <summary>
    /// A folder of the tool's own under the user's local data, made for the user alone on Linux and macOS. Not the
    /// system's temp: /tmp is shared between the users of a Linux host, and a shared, predictable path would let
    /// another user plant a cached output, swap a run's files or hold a lock.
    /// </summary>
    public static string OwnFolder(string purpose)
    {
        var path = Path.Combine(RealPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create)), "dotskit", purpose);
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    /// <summary>
    /// The path with every symbolic link on it resolved. On macOS the temp folder is under /var, a link to
    /// /private/var; dotnet sln resolves the link for one path and not for the other, and lists a project of
    /// the temp folder as ../../private/var/....
    /// </summary>
    public static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var current = Path.GetPathRoot(full)!;
        foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (new DirectoryInfo(current).ResolveLinkTarget(returnFinalTarget: true) is { } target)
            {
                current = target.FullName;
            }
        }
        return current;
    }

    /// <summary>
    /// The path with its links resolved is <paramref name="root"/> or below it: a committed link must not lead a
    /// write or a read of the solution's files outside it.
    /// </summary>
    public static bool IsInside(string root, string path)
    {
        var realRoot = RealPath(root).TrimEnd(Path.DirectorySeparatorChar);
        // A path a file has yet to take: resolved down to the folders that exist, since the rest holds no link.
        // The deepest existing folder is resolved itself, so a folder that is a link is seen as what it points at.
        var full = Path.GetFullPath(path);
        var existing = Existing(full);
        var real = Path.Combine(RealPath(existing), Path.GetRelativePath(existing, full)).TrimEnd(Path.DirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(real, realRoot, comparison) || real.StartsWith(realRoot + Path.DirectorySeparatorChar, comparison);
    }

    /// <summary>The deepest folder of the path that exists; the folders below it are yet to be created.</summary>
    private static string Existing(string folder)
    {
        var current = folder;
        while (!Directory.Exists(current) && Path.GetDirectoryName(current) is { } parent)
        {
            current = parent;
        }

        return current;
    }

    /// <summary>
    /// Writes a file of the solution whole or not at all: the content goes beside it first and then takes its place, so
    /// a run stopped in the middle leaves the file as it was, never cut short.
    /// </summary>
    public static void WriteWhole(string path, byte[] content)
    {
        var beside = path + WriteSuffix;
        File.WriteAllBytes(beside, content);
        File.Move(beside, path, overwrite: true);
    }

    /// <summary>The suffix of a file being written beside the one it replaces; git status shows one a kill left.</summary>
    private const string WriteSuffix = ".dotskit-new";

    /// <summary>A new empty folder of this run; short, since a generated solution has deep paths.</summary>
    public static string NewTemp(string purpose)
    {
        var path = Path.Combine(Run, purpose + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        // The pid marks the run for the sweep; parallel first calls race here, and a lost write is safe - the sweep
        // leaves a fresh unmarked run alone.
        if (Interlocked.Exchange(ref marked, 1) == 0)
        {
            try
            {
                File.WriteAllText(Path.Combine(Run, PidFile), Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }

        return path;
    }

    /// <summary>Removes what this run left in the temp folder; a file still held stays for the system to clear.</summary>
    public static void RemoveRunFolders()
    {
        try
        {
            DeleteTree(Run);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Deletes a folder with everything under it, read-only entries included. git writes its object files read-only,
    /// and a recursive delete stops at the first of them: a run's own folder then never goes, and every sweep that
    /// tries it fails again, which is the delay a command pays before it starts.
    /// </summary>
    internal static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(entry, attributes & ~FileAttributes.ReadOnly);
            }
        }

        Directory.Delete(path, recursive: true);
    }

    /// <summary>
    /// Removes the run folders of dotskit processes that are gone: a killed run never reaches its own cleanup, and
    /// its folder would sit on the disk for good. A live process's run, this one included, stays.
    /// </summary>
    public static void RemoveStaleRunFolders() => RemoveStaleRunFolders(OwnFolder("runs"));

    internal static void RemoveStaleRunFolders(string runs)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        // A concurrent run may delete its own folder, or a dead one's pid, between the look and the read: that is a
        // folder the sweep can no longer judge, not a reason to stop the command with a stack trace.
        List<DirectoryInfo> folders;
        try
        {
            folders = [.. new DirectoryInfo(runs).EnumerateDirectories()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return;
        }

        foreach (var run in folders)
        {
            if (string.Equals(run.FullName, Run, comparison) || Alive(run) || DateTime.UtcNow - run.CreationTimeUtc < UnmarkedGrace)
            {
                continue;
            }

            try
            {
                DeleteTree(run.FullName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
            {
            }
        }
    }

    /// <summary>A run is alive while the process its pid file names runs; no file yet means too fresh to judge.</summary>
    private static bool Alive(DirectoryInfo run)
    {
        var pidFile = Path.Combine(run.FullName, PidFile);
        string text;
        try
        {
            text = File.Exists(pidFile) ? File.ReadAllText(pidFile) : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // The run cannot be asked: it stays rather than lose a live one, and the next sweep looks again.
            return true;
        }

        if (!int.TryParse(text, out var pid))
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The process is there but cannot be asked: the run stays rather than lose a live one.
            return true;
        }
    }

    /// <summary>The bytes of every file under a folder; a folder that cannot be read counts as empty.</summary>
    public static long SizeOf(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    public static void Copy(string from, string to)
    {
        var created = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            var dir = Path.GetDirectoryName(target)!;
            if (created.Add(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.Copy(file, target, overwrite: true);
        }
    }

    /// <summary>
    /// A new tree of <paramref name="baseDir"/>'s files, where every path <paramref name="fromNext"/> takes comes from
    /// <paramref name="nextDir"/> instead: a file there is written, one only in the base is left out.
    /// </summary>
    public static string Overlay(string baseDir, string nextDir, Func<string, bool> fromNext, string? targetTree = null)
    {
        var tree = targetTree ?? NewTemp("overlay");
        var created = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var (from, file) in RelativeFiles(baseDir).Where(f => !fromNext(f)).Select(f => (baseDir, f))
            .Concat(RelativeFiles(nextDir).Where(fromNext).Select(f => (nextDir, f))))
        {
            var target = Path.Combine(tree, file);
            var dir = Path.GetDirectoryName(target)!;
            if (created.Add(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.Copy(Path.Combine(from, file), target);
        }

        return tree;
    }

    /// <summary>The template's files of a tree, relative to it, with forward slashes.</summary>
    public static IEnumerable<string> RelativeFiles(string root) =>
        FilesOf(root).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !Layout.IsIgnored(Path.GetFileName(f)));

    /// <summary>
    /// Every file of a tree, by full path, without descending into a folder that is a link: a committed link would
    /// otherwise put the files of another place - the user's other repository - among the solution's own, where a
    /// repair would rewrite them outside anything git can undo.
    /// </summary>
    public static IEnumerable<string> FilesOf(string root)
    {
        var folders = new Stack<string>([root]);
        while (folders.Count > 0)
        {
            var folder = folders.Pop();
            foreach (var child in Directory.EnumerateDirectories(folder))
            {
                if (new DirectoryInfo(child).LinkTarget is null && !Layout.IsIgnored(Path.GetFileName(child)))
                {
                    folders.Push(child);
                }
            }

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                yield return file;
            }
        }
    }
}
