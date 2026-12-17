using System.Net;
using System.Text;
using ClaudeUsageMeter.Core.Secrets;
using ClaudeUsageMeter.Core.Spend;

namespace ClaudeUsageMeter.Tests;

/// <summary>A canned HTTP server: records each request (URL and headers) and answers from a function.</summary>
internal sealed class FakeHttp : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
    public FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

    public List<(string Url, Dictionary<string, string> Headers)> Seen { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Seen.Add((request.RequestUri!.AbsoluteUri, request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase)));
        return Task.FromResult(_respond(request));
    }

    public static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

public class SpendTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 15, 0, 0, TimeSpan.FromHours(8));
    private const string FakeKey = "sk-ant-admin01-FAKE-test-key-not-real";
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    // ---------------- Periods ----------------

    [Fact]
    public void Periods_start_at_local_midnight()
    {
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8)), SpendPeriods.Start(SpendPeriod.Month, Now));
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 0, 0, 0, TimeSpan.FromHours(8)), SpendPeriods.Start(SpendPeriod.Today, Now));
    }

    [Theory]
    [InlineData(950, "950")]
    [InlineData(386_400, "386k")]
    [InlineData(1_420_000, "1.42M")]
    [InlineData(25_300_000, "25.3M")]
    [InlineData(2_000_000_000, "2B")]
    public void Token_counts_read_compactly(long tokens, string text) => Assert.Equal(text, SpendPeriods.Tokens(tokens));

    // ---------------- Anthropic ----------------

    private static (AnthropicSpendSource Source, FakeHttp Http) Anthropic(Func<HttpRequestMessage, HttpResponseMessage> respond, string? key = FakeKey)
    {
        var http = new FakeHttp(respond);
        return (new AnthropicSpendSource(new HttpClient(http), () => key, () => Now), http);
    }

    private static HttpResponseMessage AnthropicOk(HttpRequestMessage r) =>
        FakeHttp.Json(Fixture(r.RequestUri!.AbsolutePath.EndsWith("/cost") ? "anthropic-analytics-cost.json" : "anthropic-analytics-usage.json"));

    [Fact]
    public async Task Anthropic_without_a_key_makes_no_calls()
    {
        var (source, http) = Anthropic(AnthropicOk, key: null);
        var snap = await source.ReadAsync(SpendPeriod.Month);
        Assert.Equal(SpendStatus.NoKey, snap.Status);
        Assert.Empty(http.Seen);
    }

    [Fact]
    public async Task Anthropic_month_to_date_spend_and_tokens()
    {
        var (source, http) = Anthropic(AnthropicOk);
        var snap = await source.ReadAsync(SpendPeriod.Month);

        Assert.Equal(SpendStatus.Ok, snap.Status);
        Assert.Equal(412.80m, snap.Reading!.SpentUsd);
        Assert.Equal(5_590_800, snap.Reading.Tokens);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 5, 2, 11, TimeSpan.Zero), snap.Reading.DataAsOf);
        Assert.Equal(SpendPeriods.Start(SpendPeriod.Month, Now), snap.Reading.From);

        Assert.Equal(2, http.Seen.Count);
        // Local midnight on 1 Dec (UTC+8) is 16:00 UTC on 30 Nov.
        Assert.Equal("https://api.anthropic.com/v1/organizations/analytics/cost?starting_at=2026-11-30T16%3A00%3A00Z", http.Seen[0].Url);
        Assert.StartsWith("https://api.anthropic.com/v1/organizations/analytics/usage?", http.Seen[1].Url);
        Assert.All(http.Seen, s =>
        {
            Assert.Equal(FakeKey, s.Headers["x-api-key"]);
            Assert.Equal(AnthropicSpendSource.ApiVersion, s.Headers["anthropic-version"]);
            Assert.Equal(AnthropicSpendSource.BetaHeader, s.Headers["anthropic-beta"]);
        });
    }

    [Fact]
    public async Task Anthropic_only_ever_reads()
    {
        var methods = new List<HttpMethod>();
        var (source, _) = Anthropic(r => { methods.Add(r.Method); return AnthropicOk(r); });
        await source.ReadAsync(SpendPeriod.Today);
        Assert.All(methods, m => Assert.Equal(HttpMethod.Get, m));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, SpendStatus.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, SpendStatus.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests, SpendStatus.RateLimited)]
    [InlineData(HttpStatusCode.InternalServerError, SpendStatus.Error)]
    [InlineData(HttpStatusCode.NotFound, SpendStatus.FormatChanged)]
    public async Task Anthropic_http_failures_are_honest_and_key_free(HttpStatusCode code, SpendStatus expected)
    {
        var body = """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key KEY"}}""".Replace("KEY", FakeKey);
        var (source, _) = Anthropic(_ => FakeHttp.Json(body, code));
        var snap = await source.ReadAsync(SpendPeriod.Month);

        Assert.Equal(expected, snap.Status);
        Assert.Null(snap.Reading);
        Assert.False(string.IsNullOrWhiteSpace(snap.Reason));
        Assert.DoesNotContain("FAKE-test-key", snap.Reason);
    }

    [Fact]
    public async Task Anthropic_error_messages_are_scrubbed_of_keys()
    {
        var body = """{"type":"error","error":{"type":"invalid_request_error","message":"bad request for sk-ant-admin01-abcdefghijkl"}}""";
        var (source, _) = Anthropic(_ => FakeHttp.Json(body, HttpStatusCode.BadRequest));
        var snap = await source.ReadAsync(SpendPeriod.Month);

        Assert.Equal(SpendStatus.Error, snap.Status);
        Assert.Contains("[key]", snap.Reason);
        Assert.DoesNotContain("abcdefghijkl", snap.Reason);
    }

    [Fact]
    public async Task Anthropic_offline_and_unreadable_answers()
    {
        var (offline, _) = Anthropic(_ => throw new HttpRequestException("No such host is known."));
        Assert.Equal(SpendStatus.Offline, (await offline.ReadAsync(SpendPeriod.Month)).Status);

        var (garbled, _) = Anthropic(_ => FakeHttp.Json("""{"unexpected":true}"""));
        Assert.Equal(SpendStatus.FormatChanged, (await garbled.ReadAsync(SpendPeriod.Month)).Status);
    }

    [Fact]
    public async Task Anthropic_cost_still_shows_when_the_token_report_fails()
    {
        var (source, _) = Anthropic(r => r.RequestUri!.AbsolutePath.EndsWith("/cost")
            ? FakeHttp.Json(Fixture("anthropic-analytics-cost.json"))
            : FakeHttp.Json("{}", HttpStatusCode.InternalServerError));
        var snap = await source.ReadAsync(SpendPeriod.Month);

        Assert.Equal(SpendStatus.Ok, snap.Status);
        Assert.Equal(412.80m, snap.Reading!.SpentUsd);
        Assert.Null(snap.Reading.Tokens);
    }

    [Fact]
    public async Task Anthropic_follows_pages()
    {
        const string page1 = """{"data":[{"cost":{"currency":"USD","amount":"100.000000"}}],"has_more":true,"next_page":"page_2","data_refreshed_at":null}""";
        const string page2 = """{"data":[{"cost":{"currency":"USD","amount":"50.500000"}}],"has_more":false,"next_page":null,"data_refreshed_at":null}""";
        var (source, http) = Anthropic(r =>
            !r.RequestUri!.AbsolutePath.EndsWith("/cost") ? FakeHttp.Json(Fixture("anthropic-analytics-usage.json"))
            : r.RequestUri.Query.Contains("page=page_2") ? FakeHttp.Json(page2) : FakeHttp.Json(page1));
        var snap = await source.ReadAsync(SpendPeriod.Month);

        Assert.Equal(1.505m, snap.Reading!.SpentUsd);
        Assert.Contains(http.Seen, s => s.Url.EndsWith("&page=page_2"));
    }

    [Fact]
    public void Anthropic_empty_range_is_zero_with_unknown_freshness()
    {
        var parsed = AnthropicSpendSource.ParseCost("""{"data":[],"has_more":false,"next_page":null,"data_refreshed_at":null}""");
        Assert.Equal(0m, parsed.Cents);
        Assert.Null(parsed.RefreshedAt);
        Assert.Null(parsed.NextPage);
    }

    // ---------------- OpenAI ----------------

    private static (OpenAISpendSource Source, FakeHttp Http) OpenAI(Func<HttpRequestMessage, HttpResponseMessage> respond, string? key = "sk-admin-FAKE-test-key")
    {
        var http = new FakeHttp(respond);
        return (new OpenAISpendSource(new HttpClient(http), () => key, () => Now), http);
    }

    private static HttpResponseMessage OpenAIOk(HttpRequestMessage r) =>
        r.RequestUri!.AbsolutePath.EndsWith("/costs")
            ? FakeHttp.Json(Fixture(r.RequestUri.Query.Contains("page=page_AAAA") ? "openai-costs-page2.json" : "openai-costs-page1.json"))
            : FakeHttp.Json(Fixture("openai-usage-completions.json"));

    [Fact]
    public async Task OpenAI_month_to_date_spend_across_pages()
    {
        var (source, http) = OpenAI(OpenAIOk);
        var snap = await source.ReadAsync(SpendPeriod.Month);

        Assert.Equal(SpendStatus.Ok, snap.Status);
        Assert.Equal(1.81m, snap.Reading!.SpentUsd);
        Assert.Equal(386_000, snap.Reading.Tokens);

        var start = SpendPeriods.Start(SpendPeriod.Month, Now).ToUnixTimeSeconds();
        Assert.Equal($"https://api.openai.com/v1/organization/costs?start_time={start}&bucket_width=1d&limit=31", http.Seen[0].Url);
        Assert.EndsWith("&page=page_AAAA", http.Seen[1].Url);
        Assert.StartsWith("https://api.openai.com/v1/organization/usage/completions?", http.Seen[2].Url);
        Assert.All(http.Seen, s => Assert.Equal("Bearer sk-admin-FAKE-test-key", s.Headers["Authorization"]));
    }

    [Fact]
    public async Task OpenAI_without_a_key_makes_no_calls()
    {
        var (source, http) = OpenAI(OpenAIOk, key: "  ");
        Assert.Equal(SpendStatus.NoKey, (await source.ReadAsync(SpendPeriod.Month)).Status);
        Assert.Empty(http.Seen);
    }

    [Fact]
    public async Task OpenAI_rejected_key()
    {
        var body = """{"error":{"message":"Incorrect API key provided: sk-admin-****abcd.","type":"invalid_request_error"}}""";
        var (source, _) = OpenAI(_ => FakeHttp.Json(body, HttpStatusCode.Unauthorized));
        var snap = await source.ReadAsync(SpendPeriod.Month);
        Assert.Equal(SpendStatus.Unauthorized, snap.Status);
        Assert.DoesNotContain("sk-admin", snap.Reason);
    }

    // ---------------- Credential Manager ----------------

    [Fact]
    public void Memory_store_round_trip()
    {
        ISecretStore store = new MemorySecretStore();
        Assert.Null(store.Read(SecretNames.OpenAIAdminKey));
        Assert.False(store.Exists(SecretNames.OpenAIAdminKey));
        store.Write(SecretNames.OpenAIAdminKey, "x");
        Assert.Equal("x", store.Read(SecretNames.OpenAIAdminKey));
        Assert.True(store.Exists(SecretNames.OpenAIAdminKey));
        Assert.True(store.Delete(SecretNames.OpenAIAdminKey));
        Assert.False(store.Delete(SecretNames.OpenAIAdminKey));
    }

    [Fact]
    public void Windows_credential_round_trip()
    {
        if (!OperatingSystem.IsWindows()) return;
        var store = new WindowsCredentialStore();
        var name = "test-" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.Null(store.Read(name));
            Assert.False(store.Exists(name));
            store.Write(name, "  sk-test-not-a-real-key  ");
            Assert.Equal("sk-test-not-a-real-key", store.Read(name));
            Assert.True(store.Exists(name));
            store.Write(name, "sk-test-replaced");
            Assert.Equal("sk-test-replaced", store.Read(name));
        }
        finally
        {
            store.Delete(name);
        }
        Assert.Null(store.Read(name));
        Assert.False(store.Exists(name));
        Assert.False(store.Delete(name));
    }
}
