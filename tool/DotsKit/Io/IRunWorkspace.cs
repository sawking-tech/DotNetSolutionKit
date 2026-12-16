namespace DotsKit.Io;

/// <summary>
/// Isolated temporary workspace for a single CLI run or parallel test execution.
/// Replaces process-global temp state so every run/test owns and cleans up its own directory.
/// </summary>
internal interface IRunWorkspace : IDisposable
{
    string Root { get; }

    string NewTemp(string purpose);
}

internal sealed class RunWorkspace : IRunWorkspace
{
    private const string PidFile = "pid";
    private int marked;

    public RunWorkspace(string? baseFolder = null)
    {
        var parent = baseFolder ?? Folders.OwnFolder("runs");
        Root = Path.Combine(parent, Guid.NewGuid().ToString("N")[..8]);
    }

    public string Root { get; }

    public string NewTemp(string purpose)
    {
        var path = Path.Combine(Root, purpose + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        if (Interlocked.Exchange(ref marked, 1) == 0)
        {
            try
            {
                File.WriteAllText(Path.Combine(Root, PidFile), Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }

        return path;
    }

    public void Dispose()
    {
        try
        {
            Folders.DeleteTree(Root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
