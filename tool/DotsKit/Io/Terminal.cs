using DotsKit.Diagnostics;
using Microsoft.Extensions.Logging;

namespace DotsKit.Io;

/// <summary>What the person running the tool sees and answers.</summary>
internal interface ITerminal
{
    void Info(string line);

    void Error(string line);

    /// <summary>
    /// Whether a person can answer here: a pipe or CI has no one, and a question there is a pause to resume by hand,
    /// not a no (ADR-010, the consent a derived repair needs).
    /// </summary>
    bool CanAsk { get; }

    /// <summary>Asks a yes-or-no question; without someone to answer it, the answer is no.</summary>
    bool Confirm(string question);
}

internal sealed class ConsoleTerminal : ITerminal
{
    public void Info(string line) => Console.WriteLine(line);

    public void Error(string line) => Console.Error.WriteLine(line);

    /// <summary>A terminal reads its input from a person: a redirected one has no one to ask.</summary>
    public bool CanAsk => !Console.IsInputRedirected;

    public bool Confirm(string question)
    {
        // CI or a pipe has no one to answer: --yes is how to say yes there.
        if (Console.IsInputRedirected)
        {
            return false;
        }

        Console.Write($"{question} [y/N] ");
        return Console.ReadLine()?.Trim().ToLowerInvariant() is "y" or "yes";
    }
}

/// <summary>Mirrors all user-visible terminal output and confirmations into the structured diagnostic log.</summary>
internal sealed class LoggingTerminal(ITerminal inner, ILogger<LoggingTerminal> logger) : ITerminal
{
    public bool CanAsk => inner.CanAsk;

    public void Info(string line)
    {
        logger.TerminalInfo(line);
        inner.Info(line);
    }

    public void Error(string line)
    {
        logger.TerminalError(line);
        inner.Error(line);
    }

    public bool Confirm(string question)
    {
        var answer = inner.Confirm(question);
        logger.TerminalConfirm(question, answer);
        return answer;
    }
}
