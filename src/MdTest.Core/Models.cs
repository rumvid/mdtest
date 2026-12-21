using System.Globalization;
using System.Text.RegularExpressions;

namespace MdTest.Core;

public sealed class ConfigurationException(string message) : Exception(message);

public record ExpectedOutput(string Mode, string Text, int Line);

public record Example(
    string File, int Line, int Column, string Language, string Code, string Id,
    string? Session = null, string? Cwd = null, TimeSpan? Timeout = null,
    string[]? Platforms = null, string? SkipReason = null,
    int Exit = 0, string? Contains = null, string? Regex = null,
    string? StderrContains = null, ExpectedOutput? Expected = null)
{
    public string Location => $"{File}:{Line}";
}

public static class Checks
{
    public static TimeSpan Duration(string value)
    {
        var unit = value.EndsWith("ms", StringComparison.Ordinal) ? "ms" : value[^Math.Min(1, value.Length)..];
        var factor = unit switch { "ms" => 1, "s" => 1000, "m" => 60000, _ => 0 };
        if (!double.TryParse(value[..^unit.Length], NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number) ||
            number * factor is not (>= 1 and <= int.MaxValue))
            throw new ConfigurationException($"Invalid duration '{value}' (use 500ms, 30s or 2m).");
        return TimeSpan.FromMilliseconds(number * factor);
    }

    public static Regex Pattern(string pattern)
    {
        try { return new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)); }
        catch (ArgumentException ex) { throw new ConfigurationException(ex.Message); }
    }
}

public record BlockExecutionContext(Example Block, string? WorkingDirectory);
public record Execution(int ExitCode, string Stdout, string Stderr, bool ShellExited = false);

public interface IBlockRunner
{
    bool CanHandle(string language);
    Task<Execution> ExecuteAsync(BlockExecutionContext context, CancellationToken cancellationToken);
}

public interface ISessionRunner : IBlockRunner
{
    IBlockSession CreateSession(string language);
}

public interface IBlockSession : IBlockRunner, IAsyncDisposable;
