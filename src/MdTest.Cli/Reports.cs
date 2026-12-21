using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using MdTest.Core;

namespace MdTest.Cli;

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(List<Result>))]
internal partial class ReportJson : JsonSerializerContext;

public interface IReporter
{
    string Render(List<Result> results);
}

public sealed class Reports(string format) : IReporter
{
    public string Render(List<Result> results) => format switch
    {
        "json" => JsonSerializer.Serialize(results, ReportJson.Default.ListResult),
        "junit" => Junit(results),
        "markdown" => Markdown(results),
        _ => string.Join("\n", results.Select(ConsoleLine).Append(Totals(results)))
    };

    static string ConsoleLine(Result result)
    {
        var block = result.Block;
        string id = block.Id == block.Location ? "" : " " + block.Id;
        string timing = result.Status is "listed" or "skipped" ? "" : $" ({result.Milliseconds:F0} ms)";
        return $"{result.Status.ToUpperInvariant()} {block.Location}{id}{timing} {Detail(result)}".TrimEnd();
    }

    static string Totals(List<Result> results) => string.Join(", ", new[] { "passed", "failed", "skipped", "listed" }
        .Where(s => s != "listed" || results.Any(r => r.Status == "listed"))
        .Select(s => $"{results.Count(r => r.Status == s)} {s}"));

    static string Detail(Result r)
    {
        if (r.Status == "listed")
        {
            var b = r.Block;
            return $"{b.Language} session={b.Session ?? "-"} expect-exit={b.Exit}"
                + (b.Contains == null ? "" : $" expect-contains={b.Contains}")
                + (b.Regex == null ? "" : $" expect-regex={b.Regex}")
                + (b.StderrContains == null ? "" : $" expect-stderr-contains={b.StderrContains}")
                + (b.Expected == null ? "" : $" expect={b.Expected.Mode}@{b.Expected.Line}")
                + (b.SkipReason == null ? "" : $" skip={b.SkipReason}");
        }
        if (r.Status != "failed") return r.Message ?? "";
        return r.Message + (r.Stdout == "" || r.Message!.StartsWith("Output mismatch") ? "" : "\nstdout:\n" + r.Stdout)
            + (r.Stderr == "" ? "" : "\nstderr:\n" + r.Stderr);
    }

    public static string Markdown(List<Result> results)
    {
        static string Cell(string value) => WebUtility.HtmlEncode(value).Replace("|", "&#124;").ReplaceLineEndings(" ");
        var sb = new StringBuilder($"## mdtest\n\n{Totals(results)}\n\n| File | Block | Status | Duration |\n|---|---|---|---:|\n");
        foreach (var r in results)
        {
            string icon = r.Status switch { "passed" => "✅", "failed" => "❌", "skipped" => "⏭️", _ => "📋" };
            var label = r.Block.Id == r.Block.Location ? $"Line {r.Block.Line}" : $"{Cell(r.Block.Id)} (line {r.Block.Line})";
            sb.AppendLine($"| {Cell(r.Block.File)} | {label} | {icon} {r.Status} {Cell(r.Status == "failed" ? "" : Detail(r))} | {r.Milliseconds:F0} ms |");
        }
        foreach (var r in results.Where(r => r.Status == "failed"))
            sb.AppendLine($"\n<details><summary>{Cell(r.Block.Location)} · {Cell(r.Block.Id)}</summary>\n\n<pre>{WebUtility.HtmlEncode(Detail(r))}</pre>\n\n</details>");
        return sb.ToString();
    }

    static string Junit(List<Result> results)
    {
        static string Clean(string s) => string.Concat(s.EnumerateRunes().Where(c => c.Value is 9 or 10 or 13 or >= 32 and not (65534 or 65535)));
        return new XElement("testsuite", new XAttribute("name", "mdtest"), new XAttribute("tests", results.Count),
            new XAttribute("failures", results.Count(r => r.Status == "failed")),
            new XAttribute("skipped", results.Count(r => r.Status is "skipped" or "listed")),
            results.Select(r => new XElement("testcase", new XAttribute("classname", r.Block.File),
                new XAttribute("name", r.Block.Id), new XAttribute("line", r.Block.Line), new XAttribute("time", r.Milliseconds / 1000),
                r.Status == "failed" ? new XElement("failure", Clean(Detail(r))) : null,
                r.Status is "skipped" or "listed" ? new XElement("skipped", Clean(Detail(r))) : null,
                new XElement("system-out", Clean(r.Stdout)), new XElement("system-err", Clean(r.Stderr))))).ToString();
    }

    public static string Annotation(Result r)
    {
        static string Escape(string s) => s.Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A");
        var file = Escape(r.Block.File).Replace(":", "%3A").Replace(",", "%2C");
        return $"::error file={file},line={r.Block.Line},title=mdtest failed::{Escape(r.Message!)}";
    }
}
