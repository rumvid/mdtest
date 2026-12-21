using System.Globalization;
using System.Text;
using Markdig;
using Markdig.Syntax;

namespace MdTest.Core;

public interface IExampleParser
{
    IReadOnlyList<Example> Parse(string file, string source);
}

public sealed class MarkdownParser : IExampleParser
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePreciseSourceLocation().Build();

    public IReadOnlyList<Example> Parse(string file, string source)
    {
        var examples = new List<Example>();
        var document = Markdown.Parse(source, Pipeline);
        FencedCodeBlock? previous = null;
        foreach (var html in document.Descendants<HtmlBlock>())
        {
            var comment = html.Lines.ToString().Trim();
            if (!comment.StartsWith("<!--", StringComparison.Ordinal)) continue;
            var body = comment[4..].TrimStart();
            if (!body.StartsWith("mdtest:", StringComparison.Ordinal)) continue;

            try
            {
                if (!body.EndsWith("-->", StringComparison.Ordinal) || html.Lines.Count != 1)
                    throw new ConfigurationException("Expected a single-line mdtest comment ending in -->.");
                var (kind, attrs) = Directive.Read(body[7..^3]);
                var parent = html.Parent!;
                int index = parent.IndexOf(html);
                if (kind == "expect" && (previous is null || index == 0 || parent[index - 1] != previous))
                    throw new ConfigurationException("mdtest: expect requires a preceding mdtest: run block.");
                if (index + 1 >= parent.Count || parent[index + 1] is not FencedCodeBlock fence)
                    throw new ConfigurationException($"Expected a fenced code block after mdtest: {kind}.");
                if (fence.ClosingFencedCharCount == 0)
                    throw new ConfigurationException($"Unclosed code fence at line {fence.Line + 1}.");

                // Markdig removes container indentation. Preserve the final content newline for exact matching.
                var text = new StringBuilder();
                for (int i = 0; i < fence.Lines.Count; i++)
                    text.Append(fence.Lines.Lines[i].Slice.ToString()).Append('\n');

                if (kind == "run")
                {
                    examples.Add(Run(file, fence, text.ToString(), attrs));
                    previous = fence;
                }
                else
                {
                    string mode = attrs.GetValueOrDefault("match", "trimmed");
                    if (mode is not ("trimmed" or "exact" or "contains" or "regex"))
                        throw new ConfigurationException($"Unknown match mode '{mode}'.");
                    string value = mode is "regex" or "contains" ? text.ToString().TrimEnd('\n') : text.ToString();
                    if (mode == "regex") Checks.Pattern(value);
                    examples[^1] = examples[^1] with { Expected = new(mode, value, fence.Line + 1) };
                    previous = null;
                }
            }
            catch (ConfigurationException ex)
            {
                throw new ConfigurationException($"{file}:{html.Line + 1}:{html.Column + 1}: {ex.Message}");
            }
        }
        return examples;
    }

    private static Example Run(string file, FencedCodeBlock fence, string code, Dictionary<string, string> attrs)
    {
        string? Get(string key) => attrs.GetValueOrDefault(key);
        if (string.IsNullOrWhiteSpace(fence.Info)) throw new ConfigurationException("Missing fence language.");
        int line = fence.Line + 1;
        if (!int.TryParse(Get("expect-exit") ?? "0", NumberStyles.Integer, CultureInfo.InvariantCulture, out int exit))
            throw new ConfigurationException("expect-exit requires an integer.");
        if (Get("expect-regex") is { } pattern) Checks.Pattern(pattern);
        var platforms = Get("os")?.ToLowerInvariant().Split(',', StringSplitOptions.TrimEntries);
        if (platforms?.Any(p => p is not ("windows" or "linux" or "macos")) == true)
            throw new ConfigurationException("os must list windows, linux or macos.");
        return new(file, line, fence.Column + 1, fence.Info.ToLowerInvariant(), code,
            Get("id") ?? $"{file}:{line}", Get("session"), Get("cwd"),
            Get("timeout") is { } timeout ? Checks.Duration(timeout) : null,
            platforms, Get("skip"), exit, Get("expect-contains"), Get("expect-regex"), Get("expect-stderr-contains"));
    }
}

internal static class Directive
{
    public static (string, Dictionary<string, string>) Read(string text)
    {
        int pos = 0;
        bool More() => pos < text.Length;
        void Space() { while (More() && char.IsWhiteSpace(text[pos])) pos++; }
        string Word()
        {
            int start = pos;
            while (More() && !char.IsWhiteSpace(text[pos]) && text[pos] != '=') pos++;
            return text[start..pos];
        }
        string Value()
        {
            if (!More() || text[pos] is not ('"' or '\'')) return Word();
            char quote = text[pos++];
            var value = new StringBuilder();
            while (More())
            {
                char c = text[pos++];
                if (c == quote)
                {
                    if (More() && !char.IsWhiteSpace(text[pos]))
                        throw new ConfigurationException("Expected space after quoted value.");
                    return value.ToString();
                }
                if (c == '\\' && More() && text[pos] == quote) c = text[pos++];
                value.Append(c);
            }
            throw new ConfigurationException("Unterminated quoted value.");
        }

        Space();
        string kind = Word();
        if (kind is not ("run" or "expect")) throw new ConfigurationException($"Unknown directive '{kind}'.");
        var attrs = new Dictionary<string, string>();
        Space();
        while (More())
        {
            string key = Word();
            if (kind == "expect" ? key != "match" : key is not ("id" or "cwd" or "timeout" or "session"
                or "os" or "expect-exit" or "expect-contains" or "expect-regex" or "expect-stderr-contains" or "skip"))
                throw new ConfigurationException($"Unknown {kind} attribute '{key}'.");
            string value;
            if (More() && text[pos] == '=')
            {
                pos++;
                value = Value();
                if (string.IsNullOrWhiteSpace(value))
                    throw new ConfigurationException($"Expected value for '{key}'.");
            }
            else if (key == "skip") value = "explicit skip";
            else throw new ConfigurationException($"Expected '=' after '{key}'.");
            if (!attrs.TryAdd(key, value)) throw new ConfigurationException($"Duplicate attribute '{key}'.");
            Space();
        }
        return (kind, attrs);
    }
}
