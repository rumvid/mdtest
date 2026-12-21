# mdtest

Run the shell examples in your Markdown and find stale instructions before a reader does. Only fenced blocks marked with a standalone HTML comment run. The comments stay invisible in rendered docs.

## Try it

With the .NET 10 SDK, run these commands from the checkout.

```sh
dotnet test
dotnet run --project src/MdTest.Cli -- list README.md
dotnet run --project src/MdTest.Cli -- run README.md
```

Install [MdTest.Cli from NuGet](https://www.nuget.org/packages/MdTest.Cli/) with the .NET 10 SDK. The executable is `mdtest`.

```sh
dotnet tool install -g MdTest.Cli
mdtest run README.md
```

Alternatively, download the matching executable from [GitHub Releases](https://github.com/rumvid/mdtest/releases) and rename it to `mdtest` (`mdtest.exe` on Windows). On Unix run `chmod +x mdtest`.

## A working example

The following is both an example and a test that runs in this repository's CI. View the Markdown source to see the directives.

<!-- mdtest: run id=greeting timeout=10s expect-contains="hello" -->
```bash
echo "hello world"
```

<!-- mdtest: expect match=trimmed -->
```text
hello world
```

Copy this syntax into another document.

````markdown
<!-- mdtest: run id=version expect-regex="v\d+" -->
```sh
echo v1.2.3
```

<!-- mdtest: expect -->
```text
v1.2.3
```
````

## Usage

```text
mdtest list [paths...] [--filter glob-or-id]
mdtest run [paths...] [--filter glob-or-id] [--dry-run] [--fail-fast]
           [--timeout 60s] [--format console|markdown|json|junit] [--report file]
           [--github-annotations [true|false]] [--github-summary [true|false]]
```

Paths default to the current tree. Directories include Markdown files recursively, excluding linked directories and .git, bin, obj, artifacts and node_modules. Use forward slashes in quoted filters such as `'docs/**/*.md'`. Filters match paths relative to the invocation directory or IDs. Only selected steps run, including within sessions. List and dry-run parse without executing. Reports go to stdout unless a file is specified. Exit codes are 0 for success (including skips), 1 for failed checks or timeouts and 2 for usage, configuration or parse errors.

## Directives

Put one `<!-- mdtest: run ... -->` before each runnable fence. Quote values with spaces. A following `<!-- mdtest: expect match=trimmed -->` and a second fence test stdout.

| Attribute | Meaning |
|---|---|
| id | Step name, defaults to file and opening fence line |
| session | Reuse a shell within this file, preserving directory and variables. A failure or shell exit aborts the rest of that session. |
| cwd | Directory relative to the Markdown file, absolute path, or `temp` for a fresh directory removed after the run. Defaults to the invocation directory or existing session directory. |
| timeout | Per-step override such as 500ms, 30s or 2m |
| os | Comma-separated subset of linux, macos, windows |
| expect-exit | Integer exit status, default 0 |
| expect-contains, expect-regex | Substring or .NET regular expression on stdout |
| expect-stderr-contains | Substring on stderr |
| skip | Skip unconditionally, optionally with `skip="reason"` |

Trimmed matching converts line endings to LF and strips outer whitespace. Exact compares raw stdout with LF-delimited fence content including the last newline. Contains and regex omit trailing fence newlines from the pattern. Regex matching has a one-second limit.

Supported shells are bash and sh (Git Bash on Windows), pwsh or powershell (PowerShell 7 with Windows PowerShell fallback), and cmd or bat (Windows only). Use noninteractive scripts that finish their foreground work before returning. Each example gets a separate process unless it names a session.

## GitHub Actions

This example requires a published v1 release and a matching v1 ref.

```yaml
permissions:
  contents: read
steps:
  - uses: actions/checkout@v4
  - uses: rumvid/mdtest@v1
    with:
      paths: README.md docs/
```

The action accepts whitespace-separated paths. Pin an exact release tag for reproducibility. GitHub Actions enables inline errors automatically. When GITHUB_STEP_SUMMARY is set, mdtest appends a Markdown report. Pass `--github-annotations false` or `--github-summary false` to disable either.

**Run trusted documents only.** Examples have the runner's permissions, environment and network access. Use disposable runners with minimal permissions and no secrets for pull requests. Avoid running untrusted checkouts under pull_request_target. Reports can include commands and captured output.

## Release

Push a tag such as `v1.0.0` to test and publish the four native executables and the NuGet tool. Maintain the v1 ref separately and run the **Verify published action** workflow after updating it. For local builds use `dotnet publish src/MdTest.Cli -c Release -r win-x64` with the platform's native build tools or `dotnet pack src/MdTest.Cli -c Release -o artifacts` for the portable tool.

Configure [NuGet Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) for `rumvid/mdtest`, workflow `release.yml`, package `MdTest.Cli`, with no environment. Set the GitHub Actions repository variable `NUGET_USER` to the NuGet profile name. The **Release** workflow also accepts an existing release tag on manual runs from main. It tests the package without publishing unless the publish checkbox is selected.

MIT licensed.
