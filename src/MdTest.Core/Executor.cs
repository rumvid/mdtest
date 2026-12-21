using System.Diagnostics;
using System.Text.RegularExpressions;

namespace MdTest.Core;

public record Result(Example Block, string Status, string? Message = null, double Milliseconds = 0,
    int? ExitCode = null, string Stdout = "", string Stderr = "");

public static class Assertions
{
    public static string? Failure(Example block, Execution run)
    {
        if (block.Exit != run.ExitCode) return $"Expected exit code {block.Exit}, got {run.ExitCode}.";
        if (block.Contains is { } contains && !run.Stdout.Contains(contains))
            return $"Expected stdout to contain '{contains}'.";
        if (block.StderrContains is { } error && !run.Stderr.Contains(error))
            return $"Expected stderr to contain '{error}'.";
        if (block.Regex is { } regex && !Checks.Pattern(regex).IsMatch(run.Stdout))
            return $"Expected stdout to match /{regex}/.";
        if (block.Expected is not { } expected) return null;
        string a = expected.Text, b = run.Stdout;
        bool matches = expected.Mode switch
        {
            "exact" => a == b,
            "contains" => b.ReplaceLineEndings("\n").Contains(a),
            "regex" => Checks.Pattern(a).IsMatch(b),
            _ => a.ReplaceLineEndings("\n").Trim() == b.ReplaceLineEndings("\n").Trim()
        };
        static string Lines(string s, string prefix) => prefix + s.Replace("\r", "\\r").Replace("\n", "\n" + prefix);
        return matches ? null : $"Output mismatch ({expected.Mode}, line {expected.Line})\n--- expected\n+++ actual\n"
            + Lines(a, "- ") + "\n" + Lines(b, "+ ");
    }
}

public sealed class Executor(params IBlockRunner[] runners)
{
    public async Task<List<Result>> RunAsync(IEnumerable<Example> examples, TimeSpan timeout, bool failFast,
        CancellationToken cancellationToken = default)
    {
        var results = new List<Result>();
        var sessions = new Dictionary<(string, string), IBlockSession>();
        var aborted = new HashSet<(string, string)>();
        var temporary = new List<DirectoryInfo>();
        var platform = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        bool stopped = false;
        try
        {
            foreach (var block in examples)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = (block.File, block.Session ?? "");
                string? skip = stopped ? "fail-fast" : block.SkipReason ??
                    (block.Platforms is { } os && !os.Contains(platform) ? $"excluded on {platform}" :
                    aborted.Contains(key) ? "session aborted" : null);
                if (skip != null)
                {
                    results.Add(new(block, "skipped", skip));
                    continue;
                }
                var watch = Stopwatch.StartNew();
                var limit = block.Timeout ?? timeout;
                Execution? run = null;
                string? failure;
                try
                {
                    string? cwd = null;
                    if (block.Cwd == "temp")
                    {
                        var dir = Directory.CreateTempSubdirectory("mdtest-");
                        temporary.Add(dir);
                        cwd = dir.FullName;
                    }
                    else if (block.Cwd != null)
                    {
                        cwd = Path.GetFullPath(block.Cwd, Path.GetDirectoryName(Path.GetFullPath(block.File))!);
                        if (!Directory.Exists(cwd)) throw new ConfigurationException($"{block.Location}: Missing directory {cwd}");
                    }
                    var runner = runners.FirstOrDefault(r => r.CanHandle(block.Language))
                        ?? throw new ConfigurationException($"{block.Location}: Unsupported language '{block.Language}'.");
                    if (block.Session != null)
                    {
                        if (!sessions.TryGetValue(key, out var session))
                        {
                            if (runner is not ISessionRunner factory) throw new ConfigurationException("Runner does not support sessions.");
                            sessions[key] = session = factory.CreateSession(block.Language);
                        }
                        if (!session.CanHandle(block.Language)) throw new ConfigurationException($"{block.Location}: Mixed session shells.");
                        runner = session;
                    }
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    deadline.CancelAfter(limit);
                    run = await runner.ExecuteAsync(new(block, cwd), deadline.Token);
                    failure = Assertions.Failure(block, run);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    failure = $"Timed out after {limit.TotalMilliseconds} ms.";
                }
                catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or RegexMatchTimeoutException)
                {
                    failure = ex.Message;
                }
                results.Add(new(block, failure == null ? "passed" : "failed", failure,
                    Math.Round(watch.Elapsed.TotalMilliseconds, 2), run?.ExitCode, run?.Stdout ?? "", run?.Stderr ?? ""));
                if (block.Session != null && (failure != null || run?.ShellExited == true)) aborted.Add(key);
                stopped = failure != null && failFast;
            }
            return results;
        }
        finally
        {
            foreach (var session in sessions.Values) await session.DisposeAsync();
            foreach (var dir in temporary) dir.Delete(true);
        }
    }
}
