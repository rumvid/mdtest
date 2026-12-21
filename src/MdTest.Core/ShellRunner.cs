using System.Diagnostics;
using System.Text;

namespace MdTest.Core;

public sealed class ShellRunner : ISessionRunner
{
    private static string Family(string language) => language switch
    {
        "bat" or "cmd" => "cmd",
        "powershell" or "pwsh" => "pwsh",
        _ => language
    };

    public bool CanHandle(string language) => Family(language) is "bash" or "sh" or "pwsh" or "cmd";

    public IBlockSession CreateSession(string language) => new Shell(Family(language));

    public async Task<Execution> ExecuteAsync(BlockExecutionContext context, CancellationToken cancellationToken)
    {
        await using var shell = new Shell(Family(context.Block.Language));
        return await shell.RunAsync(context, false, cancellationToken);
    }

    private static string Executable(string family)
    {
        if (family == "cmd")
        {
            if (!OperatingSystem.IsWindows()) throw new IOException("cmd.exe requires Windows.");
            return Path.Combine(Environment.SystemDirectory, "cmd.exe");
        }
        if (family == "pwsh")
        {
            if (!OperatingSystem.IsWindows()) return "pwsh";
            return OnPath("pwsh.exe") ?? Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        }
        if (!OperatingSystem.IsWindows()) return "/bin/" + family;

        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") };
        return roots.Select(root => Path.Combine(root, "Git", "bin", family + ".exe")).FirstOrDefault(File.Exists)
            ?? OnPath(family + ".exe") ?? throw new IOException($"Git Bash is required for {family} on Windows.");
    }

    private static string? OnPath(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(dir => Path.Combine(dir.Trim('"'), name))
        .FirstOrDefault(path => Path.IsPathFullyQualified(path) && File.Exists(path)
            && !string.Equals(Path.GetDirectoryName(path), Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase));

    private sealed class Shell(string family) : IBlockSession
    {
        private readonly DirectoryInfo scripts = Directory.CreateTempSubdirectory("mdtest-scripts-");
        private Process? process;

        public bool CanHandle(string language) => Family(language) == family;

        public Task<Execution> ExecuteAsync(BlockExecutionContext context, CancellationToken cancellationToken)
            => RunAsync(context, true, cancellationToken);

        public async Task<Execution> RunAsync(BlockExecutionContext context, bool session, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var id = Guid.NewGuid().ToString("N");
            var extension = family switch { "cmd" => ".cmd", "pwsh" => ".ps1", _ => ".sh" };
            var path = Path.Combine(scripts.FullName, id + extension);
            var code = context.Block.Code;
            if (process != null && context.WorkingDirectory is { } cwd)
                code = ChangeDirectory(cwd) + "\n" + code;
            if (family == "cmd") code = ("@echo off\n" + code).ReplaceLineEndings("\r\n");
            await File.WriteAllTextAsync(path, code, new UTF8Encoding(family == "pwsh"), token);

            process ??= Start(context.WorkingDirectory, session ? null : path);
            using var registration = token.Register(Kill);
            try
            {
                if (!session)
                {
                    process.StandardInput.Close();
                    var output = process.StandardOutput.ReadToEndAsync(token);
                    var error = process.StandardError.ReadToEndAsync(token);
                    await process.WaitForExitAsync(token);
                    await Task.WhenAll(output, error);
                    return new(process.ExitCode, await output, await error);
                }

                // Send only one step at a time. The two independent pipe boundaries also
                // handle output that ends without a newline, or fills one pipe completely.
                var command = family switch
                {
                    "cmd" or "pwsh" => id,
                    _ => $". {Quote(path)} </dev/null\nprintf '{id}%s\\n' \"$?\"\nprintf '{id}\\n' >&2"
                };
                process.StandardInput.NewLine = family == "cmd" ? "\r\n" : "\n";
                await process.StandardInput.WriteLineAsync(command.AsMemory(), token);
                await process.StandardInput.FlushAsync(token);
                var stdout = ReadStep(process.StandardOutput, id, token);
                var stderr = ReadStep(process.StandardError, id, token);
                await Task.WhenAll(stdout, stderr);
                var (text, status) = await stdout;
                var (errors, end) = await stderr;
                if (status == null || end == null)
                {
                    await process.WaitForExitAsync(token);
                    return new(process.ExitCode, text, errors, true);
                }
                return new(int.Parse(status, System.Globalization.CultureInfo.InvariantCulture), text, errors);
            }
            finally { token.ThrowIfCancellationRequested(); }
        }

        private static async Task<(string Text, string? Status)> ReadStep(StreamReader reader, string marker, CancellationToken token)
        {
            var text = new StringBuilder();
            var buffer = new char[4096];
            while (true)
            {
                int count = await reader.ReadAsync(buffer.AsMemory(), token);
                if (count == 0) return (text.ToString(), null);
                text.Append(buffer, 0, count);
                if (text[^1] != '\n') continue;
                int start = Math.Max(0, text.Length - marker.Length - 16);
                var tail = text.ToString(start, text.Length - start);
                int index = tail.LastIndexOf(marker, StringComparison.Ordinal);
                if (index >= 0)
                    return (text.ToString(0, start + index), tail[(index + marker.Length)..].Trim());
            }
        }

        private static string Quote(string path) => "'" + path.Replace(Path.DirectorySeparatorChar, '/').Replace("'", "'\\''") + "'";

        private string ChangeDirectory(string cwd) => family switch
        {
            "cmd" => $"cd /d \"{cwd}\" || exit /b 1",
            "pwsh" => $"Set-Location -LiteralPath '{cwd.Replace("'", "''")}' -ErrorAction Stop",
            _ => $"cd {Quote(cwd)} || return 1"
        };

        private Process Start(string? cwd, string? script)
        {
            var info = new ProcessStartInfo(Executable(family))
            {
                WorkingDirectory = cwd ?? Environment.CurrentDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            var args = info.ArgumentList;
            if (family == "cmd")
            {
                if (script == null)
                {
                    script = Path.Combine(scripts.FullName, "driver.cmd");
                    File.WriteAllText(script, """
                        @echo off
                        :next
                        set "mdtest_id="
                        set /p "mdtest_id="
                        if not defined mdtest_id exit /b
                        call "%~dp0%mdtest_id%.cmd" <nul
                        echo %mdtest_id%%errorlevel%
                        echo %mdtest_id% 1>&2
                        goto next
                        """.ReplaceLineEndings("\r\n"));
                }
                args.Add("/d");
                args.Add("/q");
                args.Add("/c");
                args.Add(script);
            }
            else if (family == "pwsh")
            {
                args.Add("-NoLogo");
                args.Add("-NoProfile");
                args.Add("-NonInteractive");
                if (script != null)
                {
                    args.Add("-File");
                    args.Add(script);
                }
                else
                {
                    info.Environment["MDTEST_SCRIPTS"] = scripts.FullName;
                    args.Add("-Command");
                    args.Add("""
                        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
                        while ($null -ne ($__mdId = [Console]::ReadLine())) {
                            $global:LASTEXITCODE = 0
                            try {
                                . (Join-Path $env:MDTEST_SCRIPTS "$__mdId.ps1")
                                $__mdStatus = if (!$? -and !$LASTEXITCODE) { 1 } else { $LASTEXITCODE }
                            } catch { [Console]::Error.WriteLine($_); $__mdStatus = 1 }
                            [Console]::Out.WriteLine("$__mdId$__mdStatus")
                            [Console]::Error.WriteLine($__mdId)
                        }
                        """);
                }
            }
            else if (script != null) args.Add(script.Replace(Path.DirectorySeparatorChar, '/'));
            return Process.Start(info) ?? throw new IOException($"Could not start {family}.");
        }

        private void Kill()
        {
            try { if (process is { HasExited: false }) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* exited concurrently */ }
        }

        public async ValueTask DisposeAsync()
        {
            if (process != null)
            {
                Kill();
                await process.WaitForExitAsync();
                process.Dispose();
            }
            scripts.Delete(true);
        }
    }
}
