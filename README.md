# ![mdtest logo](https://raw.githubusercontent.com/rumvid/mdtest/main/docs/mdtest.svg) mdtest

[![GitHub Marketplace · mdtest](https://img.shields.io/badge/GitHub_Marketplace-mdtest-208a61?logo=github&logoColor=white)](https://github.com/marketplace/actions/mdtest-markdown-tester)
[![Install MdTest.Cli](https://img.shields.io/nuget/v/MdTest.Cli?logo=nuget&label=NuGet)](https://www.nuget.org/packages/MdTest.Cli/)
[![Download native binaries](https://img.shields.io/github/v/release/rumvid/mdtest?logo=github&label=Download)](https://github.com/rumvid/mdtest/releases/latest)
[![CI](https://github.com/rumvid/mdtest/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/rumvid/mdtest/actions/workflows/ci.yml)

**Test the shell commands in your documentation.** mdtest runs marked examples, compares their output with the text your readers see, and points to the failing line on a pull request. Unmarked code blocks never run.

## GitHub Actions

Find [mdtest Markdown Tester on GitHub Marketplace](https://github.com/marketplace/actions/mdtest-markdown-tester) or save this workflow as `.github/workflows/docs.yml`. It checks your README on pushes and pull requests. The action downloads a native executable, so the runner needs no .NET setup.

```yaml
name: Test documentation
on: [push, pull_request]
permissions:
  contents: read

jobs:
  docs:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - uses: rumvid/mdtest@v1
        with:
          paths: README.md
```

The optional `paths` input accepts whitespace-separated files and directories. Use `README.md docs/` to include a documentation tree, or omit the input to scan the checkout recursively. Use `rumvid/mdtest@v1.0.1` to pin the [exact release](https://github.com/rumvid/mdtest/releases/tag/v1.0.1).

The action supports Linux x64 and ARM64, macOS ARM64, and Windows x64. Self-hosted runners need PowerShell 7 (`pwsh`) and the shells used in the examples.

**Treat Markdown changes like code changes.** Commands inherit the runner’s permissions, environment and network access. Use disposable runners with minimal permissions and no secrets for pull requests. Avoid running untrusted checkouts under `pull_request_target`. Reports can include commands and captured output.

## Mark a test

Copy this example into your README. The HTML comments stay hidden when GitHub renders the page.

````markdown
<!-- mdtest: run id=greeting timeout=10s -->
```bash
echo "hello world"
```

<!-- mdtest: expect match=trimmed -->
```text
hello world
```
````

The same test runs below in [mdtest’s own CI](https://github.com/rumvid/mdtest/actions/workflows/ci.yml).

<!-- mdtest: run id=greeting timeout=10s -->
```bash
echo "hello world"
```

<!-- mdtest: expect match=trimmed -->
```text
hello world
```

A mismatch fails the job and produces a file and line annotation. The GitHub job summary includes timings, skipped tests and expandable output differences.

## Install locally

With the .NET 10 SDK, install [MdTest.Cli](https://www.nuget.org/packages/MdTest.Cli/) and run `mdtest`.

```sh
dotnet tool install -g MdTest.Cli
mdtest list README.md
mdtest run README.md
```

For a standalone executable, download the build for your platform from [GitHub Releases](https://github.com/rumvid/mdtest/releases/latest).

| Platform | Download |
| --- | --- |
| Linux x64 | [mdtest-linux-x64](https://github.com/rumvid/mdtest/releases/latest/download/mdtest-linux-x64) |
| Linux ARM64 | [mdtest-linux-arm64](https://github.com/rumvid/mdtest/releases/latest/download/mdtest-linux-arm64) |
| macOS ARM64 | [mdtest-osx-arm64](https://github.com/rumvid/mdtest/releases/latest/download/mdtest-osx-arm64) |
| Windows x64 | [mdtest-win-x64.exe](https://github.com/rumvid/mdtest/releases/latest/download/mdtest-win-x64.exe) |

Rename the download to `mdtest` or `mdtest.exe` and place it on your PATH. On Linux and macOS, run `chmod +x mdtest` first.

## Usage

```sh
mdtest list README.md
mdtest run README.md --dry-run
mdtest run README.md --filter greeting --timeout 30s --fail-fast
mdtest run README.md --format junit --report results.xml
```

Paths default to the current tree. Directories include Markdown files recursively, excluding linked directories and .git, bin, obj, artifacts and node_modules. Use forward slashes in quoted filters such as `'docs/**/*.md'`. Filters match paths relative to the invocation directory or IDs. Only selected steps run, including within sessions. List and dry-run parse without executing. Reports go to stdout unless a file is specified. Exit codes are 0 for success (including skips), 1 for failed checks or timeouts and 2 for usage, configuration or parse errors.

Use `--format` with `console`, `markdown`, `json` or `junit`. GitHub Actions automatically enables annotations and writes a summary when `GITHUB_STEP_SUMMARY` is set. To disable either from the CLI, pass `--github-annotations false` or `--github-summary false`.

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

## Build and test

Run these commands from the repository root with the .NET 10 SDK.

```sh
dotnet test -c Release
dotnet run --project src/MdTest.Cli -- run README.md
dotnet pack src/MdTest.Cli -c Release -o artifacts
```

The [release workflow](https://github.com/rumvid/mdtest/actions/workflows/release.yml) builds native executables, publishes the tool through NuGet Trusted Publishing and verifies a clean global install. The [action verification workflow](https://github.com/rumvid/mdtest/actions/workflows/verify-action.yml) tests the published action on all four platforms.

[MIT license](https://github.com/rumvid/mdtest/blob/main/LICENSE)
