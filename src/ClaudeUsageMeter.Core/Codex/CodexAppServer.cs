using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClaudeUsageMeter.Core.Codex;

/// <summary>What one rate-limit read over the Codex app-server returned.</summary>
/// <param name="ResultJson">The JSON-RPC result of account/rateLimits/read, or null.</param>
/// <param name="ErrorCode">The JSON-RPC error code, when the server answered with an error.</param>
/// <param name="ErrorMessage">The JSON-RPC error message (or a start/exit problem), or null.</param>
public sealed record CodexRpcResult(string? ResultJson, int? ErrorCode, string? ErrorMessage, bool TimedOut, string StdErrTail);

/// <summary>
/// Reads the ChatGPT plan's Codex rate limits by running OpenAI's own CLI as
/// <c>codex app-server</c> (JSON-RPC 2.0, one JSON object per line over stdio) and asking
/// <c>account/rateLimits/read</c>. The CLI uses its own stored ChatGPT sign-in; this class never
/// reads Codex's auth files, never sends a prompt and never starts a model turn.
/// Fixed messages only: initialize, the initialized notification, then the read.
/// </summary>
public static partial class CodexAppServer
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(25);

    public static async Task<CodexRpcResult> ReadRateLimitsAsync(string exePath, TimeSpan timeout, CancellationToken cancel = default)
    {
        var psi = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = WorkingDirectory(),
        };
        if (ClaudeCli.IsShim(exePath))
        {
            ClaudeCli.UseCmdShim(psi, exePath, ["app-server"]);
        }
        else
        {
            psi.FileName = exePath;
            psi.ArgumentList.Add("app-server");
        }
        ApplyEnvironment(psi.Environment);

        using var process = new Process { StartInfo = psi };
        process.Start();
        var stdin = process.StandardInput;
        stdin.AutoFlush = true;

        var stderr = new StringBuilder();
        var stderrTask = Task.Run(async () =>
        {
            try
            {
                var buf = new char[1024];
                int n;
                while ((n = await process.StandardError.ReadAsync(buf, CancellationToken.None).ConfigureAwait(false)) > 0)
                    lock (stderr) { stderr.Append(buf, 0, n); if (stderr.Length > 4000) stderr.Remove(0, stderr.Length - 2000); }
            }
            catch (Exception) { /* process gone */ }
        });

        try
        {
            // A blocked pipe read doesn't honour cancellation, so the timeout races the whole
            // conversation and the finally below kills the process, which ends any pending read.
            var converse = ConverseAsync(process.StandardOutput, stdin, stderr);
            var finished = await Task.WhenAny(converse, Task.Delay(timeout, cancel)).ConfigureAwait(false);
            if (finished != converse)
            {
                cancel.ThrowIfCancellationRequested();
                return new CodexRpcResult(null, null, null, true, Tail(stderr));
            }
            return await converse.ConfigureAwait(false);
        }
        finally
        {
            // The server exits on end of input; make sure nothing is left behind either way.
            try { stdin.Close(); } catch (Exception) { }
            try
            {
                using var exitWait = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await process.WaitForExitAsync(exitWait.Token).ConfigureAwait(false);
            }
            catch (Exception) { }
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (Exception) { }
            await Task.WhenAny(stderrTask, Task.Delay(500, CancellationToken.None)).ConfigureAwait(false);
        }
    }

    private static async Task<CodexRpcResult> ConverseAsync(StreamReader stdout, StreamWriter stdin, StringBuilder stderr)
    {
        try
        {
            await stdin.WriteLineAsync(Json(new { jsonrpc = "2.0", id = 1, method = "initialize",
                @params = new { clientInfo = new { name = "tokenrail", title = "Tokenrail", version = "2.0.0" } } })).ConfigureAwait(false);

            while (true)
            {
                var line = await stdout.ReadLineAsync().ConfigureAwait(false);
                if (line is null)
                    return new CodexRpcResult(null, null, "Codex stopped before answering.", false, Tail(stderr));
                if (!TryParse(line, out var msg)) continue;
                if (!msg.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number) continue;   // notifications
                if (msg.TryGetProperty("method", out _)) continue;   // a request from the server: not ours to answer
                var id = idEl.GetInt32();

                if (msg.TryGetProperty("error", out var err))
                {
                    var code = err.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : (int?)null;
                    var text = err.TryGetProperty("message", out var m) ? m.ToString() : err.ToString();
                    var data = err.TryGetProperty("data", out var d) ? " " + d.ToString() : "";
                    return new CodexRpcResult(null, code, (text + data).Trim(), false, Tail(stderr));
                }
                if (id == 1)
                {
                    await stdin.WriteLineAsync(Json(new { jsonrpc = "2.0", method = "initialized" })).ConfigureAwait(false);
                    await stdin.WriteLineAsync(Json(new { jsonrpc = "2.0", id = 2, method = "account/rateLimits/read", @params = new { } })).ConfigureAwait(false);
                }
                else if (id == 2)
                {
                    var result = msg.TryGetProperty("result", out var r) ? r.GetRawText() : null;
                    return new CodexRpcResult(result, null, result is null ? "Codex answered without a result." : null, false, Tail(stderr));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            return new CodexRpcResult(null, null, "Codex closed the connection.", false, Tail(stderr));
        }
    }

    private static string Json(object o) => JsonSerializer.Serialize(o);

    private static bool TryParse(string line, out JsonElement msg)
    {
        msg = default;
        if (string.IsNullOrWhiteSpace(line) || line[0] != '{') return false;
        try
        {
            using var doc = JsonDocument.Parse(line);
            msg = doc.RootElement.Clone();
            return true;
        }
        catch (JsonException) { return false; }
    }

    private static string Tail(StringBuilder sb)
    {
        lock (sb) return sb.Length <= 600 ? sb.ToString() : sb.ToString(sb.Length - 600, 600);
    }

    [GeneratedRegex(@"^CODEX_(?!HOME$)", RegexOptions.IgnoreCase)]
    private static partial Regex CodexSessionScoped();

    /// <summary>
    /// Same clean environment as the Claude CLI child, minus any Codex session variables inherited from
    /// a parent Codex session (CODEX_HOME, which points at the user's Codex folder, is kept).
    /// </summary>
    public static void ApplyEnvironment(IDictionary<string, string?> env) =>
        ApplyEnvironment(env, ChildEnvironment.PersistentVariableNames());

    public static void ApplyEnvironment(IDictionary<string, string?> env, ISet<string> persistentNames)
    {
        ChildEnvironment.Apply(env, persistentNames);
        foreach (var key in env.Keys.ToList())
            if (CodexSessionScoped().IsMatch(key) && !persistentNames.Contains(key)) env.Remove(key);
    }

    private static string WorkingDirectory()
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tokenrail", "codex");
            Directory.CreateDirectory(dir);
            return dir;
        }
        catch (Exception)
        {
            return Path.GetTempPath();
        }
    }
}
