using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ClaudeGameAssist;

/// <summary>
/// Talks to the Claude Code CLI in print mode ("claude -p").
/// The prompt is passed via stdin (no shell-escaping issues), the reply is read
/// as JSON, and the session id is kept so every message continues one conversation.
/// The working directory is the screenshots folder, so Claude's Read tool can open
/// captured screenshots without extra permission prompts.
/// </summary>
public class ClaudeCliService
{
    public string? SessionId { get; set; }

    private const string Persona =
        "You are Claude Game Assist, a gaming copilot overlay on a Windows 11 gaming PC or handheld. " +
        "The player is asking from inside or next to a running game, so keep answers short and scannable: " +
        "a few sentences or a tight bullet list, no tables, minimal markdown. " +
        "If the message starts with a line like [screenshot: FILE], first use the Read tool on that file name " +
        "in your working directory to see the screen, then answer based on what you actually see. " +
        "Use WebSearch or WebFetch when a walkthrough, build guide, patch info or other current gaming " +
        "knowledge would help. Avoid spoilers beyond what was asked. " +
        "You cannot run commands or edit files in this mode; only read screenshot files and search the web.";

    public async Task<ClaudeResult> SendAsync(AppSettings settings, string userText, string? screenshotPath, CancellationToken ct)
    {
        string prompt = screenshotPath != null
            ? $"[screenshot: {Path.GetFileName(screenshotPath)}]\n\n{userText}"
            : userText;

        var args = new List<string>();
        if (!string.IsNullOrEmpty(SessionId))
        {
            args.Add("--resume");
            args.Add(SessionId);
        }
        args.Add("-p");
        args.Add("--output-format");
        args.Add("json");
        args.Add("--append-system-prompt");
        args.Add(Persona);
        if (!string.IsNullOrWhiteSpace(settings.AllowedTools))
        {
            args.Add("--allowedTools");
            args.Add(settings.AllowedTools.Trim());
        }
        if (!string.IsNullOrWhiteSpace(settings.Model))
        {
            args.Add("--model");
            args.Add(settings.Model.Trim());
        }
        if (!string.IsNullOrWhiteSpace(settings.ExtraArgs))
            args.AddRange(settings.ExtraArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        string? exe = ResolveClaude(settings.ClaudePath);
        if (exe == null)
        {
            return new ClaudeResult(false, "", SessionId,
                "Claude Code CLI not found. Install it from https://claude.com/claude-code, run `claude` once in a terminal to sign in, then set the path in Settings if needed.");
        }

        Storage.EnsureDirs();
        var psi = new ProcessStartInfo
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Storage.ScreenshotDir,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        // npm installs claude as a .cmd shim, which must be launched through cmd.exe
        string ext = Path.GetExtension(exe).ToLowerInvariant();
        if (ext is ".cmd" or ".bat")
        {
            psi.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            var sb = new StringBuilder("/d /s /c \"");
            sb.Append(Quote(exe));
            foreach (var a in args) sb.Append(' ').Append(Quote(a));
            sb.Append('"');
            psi.Arguments = sb.ToString();
        }
        else
        {
            psi.FileName = exe;
            foreach (var a in args) psi.ArgumentList.Add(a);
        }

        try
        {
            using var proc = new Process { StartInfo = psi };
            proc.Start();

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();

            await proc.StandardInput.WriteAsync(prompt);
            proc.StandardInput.Close();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(30, settings.TimeoutSeconds)));
            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return new ClaudeResult(false, "", SessionId,
                    ct.IsCancellationRequested ? "Stopped." : $"Claude took longer than {settings.TimeoutSeconds}s and was stopped.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;

            var parsed = ParseJsonResult(stdout);
            if (parsed != null)
            {
                var (text, sid, isError) = parsed.Value;
                if (sid != null) SessionId = sid;
                if (!isError && !string.IsNullOrEmpty(text))
                    return new ClaudeResult(true, text.Trim(), SessionId, null);
                string err = !string.IsNullOrWhiteSpace(text) ? text! : stderr;
                return new ClaudeResult(false, "", SessionId,
                    Hint(string.IsNullOrWhiteSpace(err) ? "Claude returned an error." : err.Trim()));
            }

            if (proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
                return new ClaudeResult(true, stdout.Trim(), SessionId, null);

            return new ClaudeResult(false, "", SessionId,
                Hint(string.IsNullOrWhiteSpace(stderr) ? $"claude exited with code {proc.ExitCode}." : stderr.Trim()));
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new ClaudeResult(false, "", SessionId,
                $"Could not start '{exe}'. Check the Claude CLI path in Settings.");
        }
        catch (Exception ex)
        {
            return new ClaudeResult(false, "", SessionId, ex.Message);
        }
    }

    private static (string? text, string? sessionId, bool isError)? ParseJsonResult(string stdout)
    {
        string trimmed = stdout.Trim();
        int start = trimmed.IndexOf('{');
        int arrStart = trimmed.IndexOf('[');
        if (arrStart >= 0 && (start < 0 || arrStart < start)) start = arrStart;
        if (start < 0) return null;

        try
        {
            using var doc = JsonDocument.Parse(trimmed[start..]);
            JsonElement result = default;
            bool found = false;

            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                result = doc.RootElement;
                found = true;
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (el.ValueKind == JsonValueKind.Object &&
                        el.TryGetProperty("type", out var ty) && ty.GetString() == "result")
                    {
                        result = el;
                        found = true;
                    }
                }
            }
            if (!found) return null;

            string? text = result.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.String
                ? r.GetString() : null;
            string? sid = result.TryGetProperty("session_id", out var s) && s.ValueKind == JsonValueKind.String
                ? s.GetString() : null;
            bool isError = result.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True;
            return (text, sid, isError);
        }
        catch
        {
            return null;
        }
    }

    private static string Hint(string error)
    {
        string low = error.ToLowerInvariant();
        if (low.Contains("login") || low.Contains("log in") || low.Contains("authent") ||
            low.Contains("api key") || low.Contains("credential"))
        {
            return error + "\n\nTip: open a terminal, run `claude`, and sign in once — the widget reuses that login.";
        }
        return error;
    }

    public static string? ResolveClaude(string configured)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(configured) && (configured.Contains('\\') || configured.Contains('/')))
            {
                string p = Environment.ExpandEnvironmentVariables(configured.Trim());
                return File.Exists(p) ? p : null;
            }

            string name = string.IsNullOrWhiteSpace(configured) ? "claude" : configured.Trim();
            var extensions = new[] { ".exe", ".cmd", ".bat", "" };

            var dirs = new List<string>
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"),
            };
            string pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            dirs.AddRange(pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));

            foreach (var dir in dirs)
            {
                foreach (var extension in extensions)
                {
                    try
                    {
                        string candidate = Path.Combine(dir.Trim(), name + extension);
                        if (File.Exists(candidate)) return candidate;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return null;
    }

    /// <summary>Quotes one argument for a cmd.exe command line (standard MSVCRT rules).</summary>
    private static string Quote(string arg)
    {
        if (arg.Length > 0 && !arg.Any(c => c is ' ' or '\t' or '"'))
            return arg;

        var sb = new StringBuilder("\"");
        int backslashes = 0;
        foreach (char c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1).Append('"');
                backslashes = 0;
                continue;
            }
            sb.Append('\\', backslashes).Append(c);
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }
}
