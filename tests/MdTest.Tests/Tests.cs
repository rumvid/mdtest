using System.Text.Json;
using System.Xml.Linq;
using MdTest.Cli;
using MdTest.Core;
using Xunit;

namespace MdTest.Tests;

public class Tests
{
    static IReadOnlyList<Example> Parse(string text) => new MarkdownParser().Parse("doc.md", text);
    static Example Step(string code) => new("doc.md", 2, 1, "bash", code, "step");
    static Task<List<Result>> Execute(params Example[] steps) =>
        new Executor(new ShellRunner()).RunAsync(steps, TimeSpan.FromSeconds(10), false);

    [Fact]
    public void OnlyRealCommentsOptIn()
    {
        var b = Assert.Single(Parse("""
            ~~~~markdown
            <!-- mdtest: run -->
            ~~~bash
            echo hidden
            ~~~
            ~~~~
            ~~~sh
            echo ignored
            ~~~
            <!-- mdtest: run id="a b" expect-regex="\d+" skip="requires login" timeout=2m -->
            ~~~bash
            echo 12
            ~~~
            """));
        Assert.Equal((11, 1, "a b", "requires login"), (b.Line, b.Column, b.Id, b.SkipReason));
        Assert.Equal(@"\d+", b.Regex);
        Assert.Equal(TimeSpan.FromMinutes(2), b.Timeout);
    }

    [Theory]
    [InlineData("expect")]
    [InlineData("run unknown=1")]
    [InlineData("run timeout=0s")]
    [InlineData("run id=x id=y")]
    [InlineData("run os=win")]
    [InlineData("run expect-regex=[")]
    [InlineData("run id=\"open")]
    public void InvalidDirectivesHaveLocations(string directive)
    {
        var error = Assert.Throws<ConfigurationException>(() => Parse($"\n<!-- mdtest: {directive} -->\n~~~bash\ntrue\n~~~"));
        Assert.StartsWith("doc.md:2:", error.Message);
    }

    [Theory]
    [InlineData("trimmed", "  abc\r\n", true)]
    [InlineData("exact", "abc\n", true)]
    [InlineData("exact", "abc", false)]
    [InlineData("contains", "123abc4", true)]
    [InlineData("regex", "abcd", true)]
    public void OutputChecks(string mode, string stdout, bool pass)
    {
        var b = Assert.Single(Parse($"<!-- mdtest: run -->\n~~~sh\ntrue\n~~~\n\n<!-- mdtest: expect match={mode} -->\n~~~text\nabc\n~~~"));
        Assert.Equal("doc.md:2", b.Id);
        Assert.Equal(pass, Assertions.Failure(b, new(0, stdout, "")) == null);
    }

    [Fact]
    public async Task RealShells()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "shells.md");
        var results = await Execute(Parse(File.ReadAllText(file)).ToArray());
        Assert.Equal(7, results.Count);
        foreach (var r in results)
            Assert.True(r.Status == (r.Block.Platforms != null && !OperatingSystem.IsWindows() ? "skipped" : "passed"), r.Message);
        Assert.Equal("started", results[0].Stdout);
    }

    [Fact]
    public async Task SessionFailureAbortsOnlyThatSession()
    {
        var results = await Execute(Step("export VAL=secret; false") with { Session = "s" },
            Step("true") with { Session = "s" }, Step("echo $VAL") with { Regex = @"^\s*$" });
        Assert.Equal(new[] { "failed", "skipped", "passed" }, results.Select(r => r.Status));
        Assert.Equal(1, results[0].ExitCode);
    }

    [Fact]
    public async Task SkippedStepsNeverStart()
    {
        var results = await Execute(Step("exit 1") with { SkipReason = "manual" },
            Step("exit 1") with { Platforms = OperatingSystem.IsWindows() ? ["linux"] : ["windows"] });
        Assert.All(results, r => Assert.Equal("skipped", r.Status));
        Assert.Equal("manual", results[0].Message);
    }

    [Fact]
    public async Task IsolatedProcessesDoNotShareExports()
    {
        var results = await Execute(Step("export MDTEST_LOCAL_CHECK=secret"),
            Step("echo $MDTEST_LOCAL_CHECK") with { Regex = @"^\s*$" });
        Assert.All(results, r => Assert.Equal("passed", r.Status));
    }

    [Fact]
    public async Task TimeoutAndFailFast()
    {
        var results = await new Executor(new ShellRunner()).RunAsync([Step("sleep 10"), Step("true")],
            TimeSpan.FromMilliseconds(300), true);
        Assert.Contains("Timed out", results[0].Message);
        Assert.True(results[0].Milliseconds < 8000);
        Assert.Equal("skipped", results[1].Status);
    }

    [Fact]
    public void ReportsEscapeCapturedOutput()
    {
        List<Result> results = [new(Step("false"), "failed", "oops\n<bad>", 1, 1, "a&b", "\u001b[31m")];
        Assert.Contains("%0A", Reports.Annotation(results[0]));
        Assert.Contains("&lt;bad&gt;", Reports.Markdown(results));
        Assert.Equal("a&b", XDocument.Parse(new Reports("junit").Render(results)).Descendants("system-out").Single().Value);
        using var report = JsonDocument.Parse(new Reports("json").Render(results));
        Assert.Equal("failed", report.RootElement[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task CliReportsAndExitCodes()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(dir.FullName, "doc.md"), report = Path.Combine(dir.FullName, "output.json");
            File.WriteAllText(file, "<!-- mdtest: run id=fail -->\n~~~bash\nexit 2\n~~~");
            string[] args = ["run", file, "--format", "json", "--report", report, "--github-summary", "false", "--github-annotations", "false"];
            Assert.Equal(0, await Program.Main([.. args, "--dry-run"]));
            Assert.Contains("listed", File.ReadAllText(report));
            Assert.Equal(0, await Program.Main([.. args, "--filter", "other"]));
            Assert.Equal(1, await Program.Main(args));
            Assert.Equal(2, await Program.Main(["run", file, "--timeout", "never"]));
        }
        finally { dir.Delete(true); }
    }
}
