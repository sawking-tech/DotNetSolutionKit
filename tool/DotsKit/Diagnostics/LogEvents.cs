using Microsoft.Extensions.Logging;

namespace DotsKit.Diagnostics;

/// <summary>Source-generated high-performance structured log events (<c>CA1848</c>).</summary>
internal static partial class LogEvents
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Command {Command} started in {Folder}")]
    public static partial void CommandStarted(this ILogger logger, string command, string folder);

    [LoggerMessage(Level = LogLevel.Information, Message = "Command {Command} completed with {ExitCode}")]
    public static partial void CommandCompleted(this ILogger logger, string command, ExitCode exitCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Command cancelled by user")]
    public static partial void CommandCancelled(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "File system error")]
    public static partial void FileSystemError(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "External tool launch error")]
    public static partial void ExternalToolError(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Command failed with expected error")]
    public static partial void ExpectedCommandError(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Unhandled exception")]
    public static partial void UnhandledException(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Plan phase {Phase} started")]
    public static partial void PlanPhaseStarted(this ILogger logger, string phase);

    [LoggerMessage(Level = LogLevel.Information, Message = "Plan phase {Phase} completed in {ElapsedMs} ms")]
    public static partial void PlanPhaseCompleted(this ILogger logger, string phase, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Execution stage started for target {TargetVersion}")]
    public static partial void ExecutionStarted(this ILogger logger, string targetVersion);

    [LoggerMessage(Level = LogLevel.Information, Message = "Execution stage cancelled by user before write in {ElapsedMs} ms")]
    public static partial void ExecutionCancelled(this ILogger logger, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Execution stage completed with {ExitCode} ({ConflictsCount} conflicts) in {ElapsedMs} ms")]
    public static partial void ExecutionCompleted(this ILogger logger, ExitCode exitCode, int conflictsCount, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Build gate cancelled after write")]
    public static partial void BuildGateCancelled(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Terminal info: {Line}")]
    public static partial void TerminalInfo(this ILogger logger, string line);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Terminal error: {Line}")]
    public static partial void TerminalError(this ILogger logger, string line);

    [LoggerMessage(Level = LogLevel.Information, Message = "Terminal confirm: {Question} -> {Answer}")]
    public static partial void TerminalConfirm(this ILogger logger, string question, bool answer);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Process {Program} {Arguments} exited with {ExitCode} in {ElapsedMs} ms")]
    public static partial void ProcessCompleted(this ILogger logger, string program, string arguments, int exitCode, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Upgrade part {Part} started for target {TargetVersion}")]
    public static partial void UpgradePartStarted(this ILogger logger, string part, string targetVersion);

    [LoggerMessage(Level = LogLevel.Information, Message = "Upgrade part {Part} finished with {ExitCode}")]
    public static partial void UpgradePartCompleted(this ILogger logger, string part, ExitCode exitCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to roll back uncommitted commit {Commit}")]
    public static partial void UncommittedRollbackFailed(this ILogger logger, string commit, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "HTTP {Method} {Uri} failed ({Reason}); retrying attempt {Attempt} in {DelayMs} ms")]
    public static partial void HttpRetryScheduled(this ILogger logger, string method, string uri, string reason, int attempt, long delayMs);
}
