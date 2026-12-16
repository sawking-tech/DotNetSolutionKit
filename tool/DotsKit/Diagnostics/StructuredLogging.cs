using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace DotsKit.Diagnostics;

/// <summary>Resolved diagnostic logging configuration from <c>--verbose</c> and <c>DOTSKIT_LOG</c>.</summary>
internal sealed record DotsKitLogSettings(LogLevel MinLevel, string? LogFilePath, string? SolutionRoot = null)
{
    public const string EnvVar = "DOTSKIT_LOG";
    public const string LogsFolder = ".dotskit/logs";
    public const int MaxRetainedLogs = 20;

    public static readonly DotsKitLogSettings Disabled = new(LogLevel.None, null);

    public bool IsEnabled => MinLevel != LogLevel.None && LogFilePath is not null;

    /// <summary>
    /// Inside a solution, structured JSONL logging is enabled at <see cref="LogLevel.Information"/> by default
    /// (capturing terminal output, phase boundaries, and exceptions) unless <c>DOTSKIT_LOG=off|none</c>.
    /// <c>--verbose</c> or <c>DOTSKIT_LOG=debug|trace</c> lowers the threshold to capture process traces as well.
    /// Diagnostic logs never write to stdout or stderr.
    /// </summary>
    public static DotsKitLogSettings Resolve(bool verbose, string? envLevel, string? solutionRoot, TimeProvider? time = null)
    {
        var parsed = ParseLevel(envLevel);
        if (parsed == LogLevel.None || solutionRoot is null)
        {
            return Disabled;
        }

        var level = verbose
            ? (parsed is { } p && p < LogLevel.Debug ? p : LogLevel.Debug)
            : (parsed ?? LogLevel.Information);
        var now = (time ?? TimeProvider.System).GetUtcNow();
        var filePath = Path.Combine(
            solutionRoot,
            LogsFolder.Replace('/', Path.DirectorySeparatorChar),
            $"dotskit-{now:yyyyMMdd-HHmmss-fff}.jsonl");
        return new DotsKitLogSettings(level, filePath, solutionRoot);
    }

    internal static LogLevel? ParseLevel(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "trace" => LogLevel.Trace,
        "debug" => LogLevel.Debug,
        "info" or "information" => LogLevel.Information,
        "warn" or "warning" => LogLevel.Warning,
        "error" => LogLevel.Error,
        "critical" => LogLevel.Critical,
        "none" or "off" => LogLevel.None,
        _ => LogLevel.Information,
    };
}

/// <summary>Keeps tool-owned folders (<c>.dotskit/plans/</c>, <c>.dotskit/logs/</c>) out of <c>git status</c> via <c>.git/info/exclude</c>.</summary>
internal static class GitExclude
{
    public static void EnsureExcluded(string root, string rule)
    {
        try
        {
            var dotGit = Path.Combine(root, ".git");
            if (File.Exists(dotGit) && File.ReadAllText(dotGit) is { } pointer && pointer.StartsWith("gitdir:", StringComparison.Ordinal))
            {
                dotGit = Path.GetFullPath(Path.Combine(root, pointer["gitdir:".Length..].Trim()));
                var common = Path.Combine(dotGit, "commondir");
                if (File.Exists(common) && File.ReadAllText(common).Trim() is { Length: > 0 } until)
                {
                    dotGit = Path.GetFullPath(Path.Combine(dotGit, until));
                }
            }

            if (!Directory.Exists(dotGit))
            {
                return;
            }

            var info = Path.Combine(dotGit, "info");
            var exclude = Path.Combine(info, "exclude");
            if (!File.Exists(exclude) || !File.ReadAllLines(exclude).Contains(rule, StringComparer.Ordinal))
            {
                Directory.CreateDirectory(info);
                var startsLine = !File.Exists(exclude) || new FileInfo(exclude).Length == 0;
                File.AppendAllText(exclude, (startsLine ? "" : "\n") + rule + "\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Writes structured JSON Lines (JSONL) diagnostic logs to a file for user bug reports, rotating old files.</summary>
internal sealed class JsonLinesFileLoggerProvider : ILoggerProvider
{
    private readonly string path;
    private readonly string? solutionRoot;
    private readonly LogLevel minLevel;
    private readonly TimeProvider time;
    private readonly int maxRetainedFiles;
    private readonly Lock gate = new();
    private StreamWriter? writer;
    private bool disposed;

    public JsonLinesFileLoggerProvider(
        string path,
        LogLevel minLevel,
        string? solutionRoot = null,
        TimeProvider? time = null,
        int maxRetainedFiles = DotsKitLogSettings.MaxRetainedLogs)
    {
        this.path = path;
        this.solutionRoot = solutionRoot;
        this.minLevel = minLevel;
        this.time = time ?? TimeProvider.System;
        this.maxRetainedFiles = maxRetainedFiles;
    }

    public ILogger CreateLogger(string categoryName) => new JsonLinesLogger(this, categoryName);

    internal bool IsEnabled(LogLevel level) => level >= minLevel && minLevel != LogLevel.None;

    internal void Write(string category, LogLevel level, string message, IReadOnlyList<KeyValuePair<string, object?>>? state, Exception? exception)
    {
        Dictionary<string, string?>? props = null;
        if (state is not null)
        {
            foreach (var kv in state)
            {
                if (kv.Key != "{OriginalFormat}")
                {
                    (props ??= new Dictionary<string, string?>(StringComparer.Ordinal))[kv.Key] = kv.Value?.ToString();
                }
            }
        }

        var entry = new
        {
            timestamp = time.GetUtcNow().ToString("O"),
            level = level.ToString(),
            category,
            message,
            properties = props is { Count: > 0 } ? props : null,
            exception = exception?.ToString(),
        };
        var line = JsonSerializer.Serialize(entry);

        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            try
            {
                if (writer is null)
                {
                    if (solutionRoot is not null)
                    {
                        GitExclude.EnsureExcluded(solutionRoot, DotsKitLogSettings.LogsFolder + "/");
                    }

                    var dir = Path.GetDirectoryName(path)!;
                    Directory.CreateDirectory(dir);
                    PruneOldLogs(dir, maxRetainedFiles);
                    writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
                }

                writer.WriteLine(line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static void PruneOldLogs(string directory, int maxRetained)
    {
        if (maxRetained <= 0)
        {
            return;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(directory, "dotskit-*.jsonl");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var old in files.OrderByDescending(static f => f, StringComparer.Ordinal).Skip(maxRetained - 1))
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            writer?.Dispose();
            writer = null;
        }
    }

    private sealed class JsonLinesLogger(JsonLinesFileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => owner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            var pairs = state as IReadOnlyList<KeyValuePair<string, object?>>;
            owner.Write(category, logLevel, message, pairs, exception);
        }
    }
}
