using System.CommandLine;
using System.Text.RegularExpressions;
using MdTest.Core;

namespace MdTest.Cli;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var root = new RootCommand("Run opt-in Markdown examples.");
        foreach (var name in new[] { "run", "list" })
        {
            var paths = new Argument<string[]>("paths") { Arity = ArgumentArity.ZeroOrMore, Description = "Markdown files or directories (default current directory)" };
            var filter = new Option<string>("--filter") { Description = "File glob or block ID" };
            var format = new Option<string>("--format") { Description = "console, markdown, json or junit" };
            var report = new Option<string>("--report") { Description = "Report file" };
            var timeout = new Option<string>("--timeout") { Description = "Default timeout (60s)" };
            var fast = new Option<bool>("--fail-fast");
            var dry = new Option<bool>("--dry-run");
            var annotations = new Option<bool>("--github-annotations") { DefaultValueFactory = _ => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" };
            var summary = new Option<bool>("--github-summary") { DefaultValueFactory = _ => Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") != null };
            var command = new Command(name, name == "run" ? "Execute examples" : "Show discovered examples") { paths, filter };
            if (name == "run")
            {
                command.Add(format); command.Add(report); command.Add(timeout); command.Add(fast);
                command.Add(dry); command.Add(annotations); command.Add(summary);
            }
            root.Add(command);
            command.SetAction(async (p, token) =>
            {
                try
                {
                    bool list = name == "list";
                    string style = list ? "console" : p.GetValue(format) ?? "console";
                    if (style is not ("console" or "json" or "markdown" or "junit")) throw new ConfigurationException($"Invalid format '{style}'.");
                    var limit = Checks.Duration(list ? "60s" : p.GetValue(timeout) ?? "60s");
                    var parser = new MarkdownParser();
                    var pattern = p.GetValue(filter);
                    var glob = pattern == null ? null : Checks.Pattern("^" + Regex.Escape(pattern)
                        .Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]") + "$");
                    var blocks = Files(p.GetValue(paths) ?? []).SelectMany(file => parser.Parse(file, File.ReadAllText(file)))
                        .Where(b => glob == null || glob.IsMatch(b.File) || glob.IsMatch(b.Id) || pattern == b.Id).ToList();
                    var results = list || p.GetValue(dry) ? blocks.Select(b => new Result(b, "listed")).ToList()
                        : await new Executor(new ShellRunner()).RunAsync(blocks, limit, p.GetValue(fast), token);
                    var output = new Reports(style).Render(results);
                    if (!list && p.GetValue(report) is { } path)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                        File.WriteAllText(path, output);
                    }
                    else Console.WriteLine(output);
                    if (!list && p.GetValue(summary) && Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { } target)
                        File.AppendAllText(target, "\n" + Reports.Markdown(results) + "\n");
                    var failures = results.Where(r => r.Status == "failed").ToList();
                    if (!list && p.GetValue(annotations))
                        foreach (var r in failures) Console.Error.WriteLine(Reports.Annotation(r));
                    return failures.Count > 0 ? 1 : 0;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ConfigurationException or ArgumentException or RegexMatchTimeoutException)
                {
                    Console.Error.WriteLine(e.Message);
                    return 2;
                }
            });
        }
        var parsed = root.Parse(args);
        var status = await parsed.InvokeAsync();
        return parsed.Errors.Count > 0 ? 2 : status;
    }

    static IEnumerable<string> Files(string[] paths)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false,
            MatchCasing = MatchCasing.CaseInsensitive
        };
        var files = new SortedSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string path in paths.Length == 0 ? ["."] : paths)
        {
            if (File.Exists(path)) files.Add(Path.GetFullPath(path));
            else if (Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path, "*.md", options))
                    if (!Path.GetRelativePath(path, file).Split(Path.DirectorySeparatorChar)
                        .Any(part => part is ".git" or "bin" or "obj" or "node_modules" or "artifacts"))
                        files.Add(Path.GetFullPath(file));
            }
            else throw new ConfigurationException($"Path not found: {path}");
        }
        return files.Select(f => Path.GetRelativePath(Environment.CurrentDirectory, f).Replace(Path.DirectorySeparatorChar, '/'));
    }
}
