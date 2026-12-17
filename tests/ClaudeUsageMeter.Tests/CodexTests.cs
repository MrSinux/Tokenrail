using System.Text.Json;
using ClaudeUsageMeter.Core;
using ClaudeUsageMeter.Core.Codex;

namespace ClaudeUsageMeter.Tests;

public class CodexTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 15, 0, 0, TimeSpan.FromHours(8));
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
    private static string FakeServer(string mode) => Path.Combine(AppContext.BaseDirectory, "Fixtures", $"fake-codex-{mode}.cmd");

    [Fact]
    public void Plus_plan_reads_two_windows_shortest_first()
    {
        var snap = CodexRateLimits.Interpret(new CodexRpcResult(Fixture("codex-ratelimits-plus.json"), null, null, false, ""), Now);

        Assert.Equal(UsageStatus.Ok, snap.Status);
        Assert.Equal("ChatGPT Plus", snap.PlanName);
        Assert.Collection(snap.Blocks,
            b =>
            {
                Assert.Equal("5-hour limit", b.Label);
                Assert.Equal(34, b.Percent);
                Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797500000), b.ResetsAt);
            },
            b =>
            {
                Assert.Equal("Weekly limit", b.Label);
                Assert.Equal(12, b.Percent);
                Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798000000), b.ResetsAt);
            });
    }

    [Fact]
    public void Windows_are_named_by_length_not_slot()
    {
        const string json = """
            { "rateLimits": {
                "primary":   { "usedPercent": 70, "windowDurationMins": 10080, "resetsAt": 1798000000 },
                "secondary": { "usedPercent": 5,  "windowDurationMins": 300,   "resetsAt": 1797500000 },
                "planType": "pro" } }
            """;
        using var doc = JsonDocument.Parse(json);
        var snap = CodexRateLimits.FromResult(doc.RootElement, Now);

        Assert.Equal(["5-hour limit", "Weekly limit"], snap.Blocks.Select(b => b.Label));
        Assert.Equal([5d, 70d], snap.Blocks.Select(b => b.Percent));
        Assert.Equal("ChatGPT Pro", snap.PlanName);
    }

    [Fact]
    public void A_plan_with_only_a_weekly_window_still_shows()
    {
        const string json = """{ "rateLimits": { "primary": null, "secondary": { "usedPercent": 41.5, "windowDurationMins": 10080, "resetsAt": null } } }""";
        using var doc = JsonDocument.Parse(json);
        var snap = CodexRateLimits.FromResult(doc.RootElement, Now);

        var block = Assert.Single(snap.Blocks);
        Assert.Equal("Weekly limit", block.Label);
        Assert.Equal(41.5, block.Percent);
        Assert.Null(block.ResetsAt);
        Assert.Null(snap.PlanName);
    }

    [Theory]
    [InlineData("""{ "rateLimits": { "primary": null, "secondary": null } }""")]
    [InlineData("""{ "somethingElse": true }""")]
    public void No_windows_is_a_format_change_not_zero(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var snap = CodexRateLimits.FromResult(doc.RootElement, Now);
        Assert.Equal(UsageStatus.FormatChanged, snap.Status);
        Assert.Empty(snap.Blocks);
    }

    [Fact]
    public void Signed_out_error_asks_to_sign_in()
    {
        var snap = CodexRateLimits.Interpret(new CodexRpcResult(null, -32600, "chatgpt authentication required to read rate limits", false, ""), Now);
        Assert.Equal(UsageStatus.LoggedOut, snap.Status);
        Assert.Contains("sign", snap.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Routine_stderr_logs_do_not_look_like_a_sign_out()
    {
        var snap = CodexRateLimits.Interpret(new CodexRpcResult(null, -32603, "internal error", false, "INFO auth manager loaded"), Now);
        Assert.Equal(UsageStatus.Error, snap.Status);
    }

    [Fact]
    public void Timeout_is_reported_as_such()
    {
        var snap = CodexRateLimits.Interpret(new CodexRpcResult(null, null, null, true, ""), Now);
        Assert.Equal(UsageStatus.Timeout, snap.Status);
    }

    [Theory]
    [InlineData(300, "5-hour limit")]
    [InlineData(10080, "Weekly limit")]
    [InlineData(1440, "Daily limit")]
    [InlineData(4320, "3-day limit")]
    [InlineData(90, "90-minute limit")]
    [InlineData(0, "Limit")]
    public void Window_labels(int minutes, string label) => Assert.Equal(label, CodexRateLimits.LabelFor(minutes));

    [Fact]
    public void Child_environment_drops_codex_session_variables_but_keeps_codex_home()
    {
        var env = new Dictionary<string, string?>
        {
            ["CODEX_HOME"] = @"C:\Users\x\.codex",
            ["CODEX_THREAD_ID"] = "t1",
            ["CODEX_SANDBOX"] = "seatbelt",
            ["CODEX_MY_SETTING"] = "kept because persistent",
            ["CLAUDE_CODE_SESSION_ID"] = "s1",
            ["PATH"] = @"C:\Windows",
        };
        CodexAppServer.ApplyEnvironment(env, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CODEX_MY_SETTING" });

        Assert.True(env.ContainsKey("CODEX_HOME"));
        Assert.True(env.ContainsKey("CODEX_MY_SETTING"));
        Assert.False(env.ContainsKey("CODEX_THREAD_ID"));
        Assert.False(env.ContainsKey("CODEX_SANDBOX"));
        Assert.False(env.ContainsKey("CLAUDE_CODE_SESSION_ID"));
        Assert.True(env.ContainsKey("PATH"));
        Assert.Equal("1", env["NO_COLOR"]);
    }

    [Fact]
    public void Newest_bundled_extension_wins()
    {
        var dirs = new[]
        {
            @"C:\u\.vscode\extensions\openai.chatgpt-26.1105.1-win32-x64",
            @"C:\u\.vscode\extensions\openai.chatgpt-26.1212.42035-win32-x64",
            @"C:\u\.vscode\extensions\openai.chatgpt-9.9.9-win32-x64",
        };
        Assert.Equal(dirs[1], CodexLocator.OrderByVersionDescending(dirs).First());
    }

    // ---- The real JSON-RPC exchange, against a stand-in server (a PowerShell script behind a .cmd shim) ----

    [Fact]
    public async Task App_server_exchange_returns_the_limits()
    {
        if (!OperatingSystem.IsWindows()) return;
        var rpc = await CodexAppServer.ReadRateLimitsAsync(FakeServer("ok"), TimeSpan.FromSeconds(30));
        Assert.False(rpc.TimedOut);
        Assert.Null(rpc.ErrorMessage);
        var snap = CodexRateLimits.Interpret(rpc, Now);
        Assert.Equal(UsageStatus.Ok, snap.Status);
        Assert.Equal(2, snap.Blocks.Count);
    }

    [Fact]
    public async Task App_server_error_is_passed_through()
    {
        if (!OperatingSystem.IsWindows()) return;
        var rpc = await CodexAppServer.ReadRateLimitsAsync(FakeServer("auth"), TimeSpan.FromSeconds(30));
        Assert.Equal(-32600, rpc.ErrorCode);
        Assert.Equal(UsageStatus.LoggedOut, CodexRateLimits.Interpret(rpc, Now).Status);
    }

    [Fact]
    public async Task A_hung_server_times_out_and_is_stopped()
    {
        if (!OperatingSystem.IsWindows()) return;
        var pidFile = Path.Combine(Path.GetTempPath(), $"fake-codex-{Guid.NewGuid():N}.pid");
        Environment.SetEnvironmentVariable("FAKE_CODEX_PIDFILE", pidFile);
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var rpc = await CodexAppServer.ReadRateLimitsAsync(FakeServer("hang"), TimeSpan.FromSeconds(6));
            Assert.True(rpc.TimedOut);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), $"took {sw.Elapsed}");

            // The stand-in server must not outlive the read.
            Assert.True(File.Exists(pidFile), "the stand-in server never reached the hang");
            var pid = int.Parse(File.ReadAllText(pidFile).Trim());
            await Task.Delay(500);
            Assert.False(IsRunning(pid), $"process {pid} still running");
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_CODEX_PIDFILE", null);
            File.Delete(pidFile);
        }
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException) { return false; }
    }
}
