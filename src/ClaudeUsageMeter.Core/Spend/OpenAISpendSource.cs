using System.Net;
using System.Text.Json;

namespace ClaudeUsageMeter.Core.Spend;

/// <summary>
/// OpenAI API spend, read-only: <c>GET /v1/organization/costs</c> (daily buckets, amount.value in
/// dollars) and <c>GET /v1/organization/usage/completions</c> (input and output tokens).
/// Needs an API Platform organization Admin key (sk-admin-...), which has no read-only scope.
/// Docs: developers.openai.com/api/reference/resources/admin (openai-openapi: usage-costs).
/// </summary>
public sealed class OpenAISpendSource(HttpClient http, Func<string?> key, Func<DateTimeOffset>? clock = null) : ISpendSource
{
    public const string BaseUrl = "https://api.openai.com";
    private const int MaxPages = 10;

    public string Id => "openai-api";
    public string DisplayName => "OpenAI";
    public string Host => "api.openai.com";

    public async Task<SpendSnapshot> ReadAsync(SpendPeriod period, CancellationToken cancel = default)
    {
        var now = (clock ?? (() => DateTimeOffset.Now))();
        var k = key();
        if (string.IsNullOrWhiteSpace(k))
            return new SpendSnapshot(SpendStatus.NoKey, null, now, "Add an OpenAI Admin key in Settings to show API spend.");

        var from = SpendPeriods.Start(period, now);
        // 1d buckets; a month has at most 31 of them.
        var query = $"?start_time={from.ToUnixTimeSeconds()}&bucket_width=1d&limit=31";
        try
        {
            decimal usd = 0;
            string? page = null;
            for (var i = 0; i < MaxPages; i++)
            {
                var (code, body) = await GetAsync("/v1/organization/costs" + query + PageParam(page), k.Trim(), cancel).ConfigureAwait(false);
                if (code != HttpStatusCode.OK) return SpendErrors.FromResponse(DisplayName, code, body, now);
                var parsed = ParseCosts(body);
                usd += parsed.Usd;
                page = parsed.NextPage;
                if (page is null) break;
            }

            long? tokens = null;
            try
            {
                long sum = 0;
                page = null;
                for (var i = 0; i < MaxPages; i++)
                {
                    var (code, body) = await GetAsync("/v1/organization/usage/completions" + query + PageParam(page), k.Trim(), cancel).ConfigureAwait(false);
                    if (code != HttpStatusCode.OK) { sum = -1; break; }
                    var parsed = ParseCompletions(body);
                    sum += parsed.Tokens;
                    page = parsed.NextPage;
                    if (page is null) break;
                }
                if (sum >= 0) tokens = sum;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception) { /* tokens are a nice-to-have; the cost already came back */ }

            return new SpendSnapshot(SpendStatus.Ok, new SpendReading(usd, tokens, from, null), now);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            return SpendErrors.FromException(DisplayName, ex, now);
        }
    }

    private static string PageParam(string? page) => page is null ? "" : "&page=" + Uri.EscapeDataString(page);

    private async Task<(HttpStatusCode Code, string Body)> GetAsync(string pathAndQuery, string apiKey, CancellationToken cancel)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, BaseUrl + pathAndQuery);
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
        using var resp = await http.SendAsync(req, cancel).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        return (resp.StatusCode, body);
    }

    /// <summary>Sums amount.value over every bucket's results. Public for tests.</summary>
    public static (decimal Usd, string? NextPage) ParseCosts(string json)
    {
        using var doc = JsonDocument.Parse(json);
        decimal usd = 0;
        foreach (var result in Results(doc.RootElement))
        {
            if (result.TryGetProperty("amount", out var amount) && amount.ValueKind == JsonValueKind.Object &&
                amount.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number)
                usd += v.GetDecimal();
        }
        return (usd, NextPage(doc.RootElement));
    }

    /// <summary>Sums input_tokens + output_tokens over every bucket's results. Public for tests.</summary>
    public static (long Tokens, string? NextPage) ParseCompletions(string json)
    {
        using var doc = JsonDocument.Parse(json);
        long tokens = 0;
        foreach (var result in Results(doc.RootElement))
        {
            if (result.TryGetProperty("input_tokens", out var i) && i.ValueKind == JsonValueKind.Number) tokens += i.GetInt64();
            if (result.TryGetProperty("output_tokens", out var o) && o.ValueKind == JsonValueKind.Number) tokens += o.GetInt64();
        }
        return (tokens, NextPage(doc.RootElement));
    }

    private static List<JsonElement> Results(JsonElement root)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new FormatException("No data array in the report.");
        var list = new List<JsonElement>();
        foreach (var bucket in data.EnumerateArray())
            if (bucket.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
                list.AddRange(results.EnumerateArray());
        return list;
    }

    private static string? NextPage(JsonElement root) =>
        root.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True &&
        root.TryGetProperty("next_page", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;
}
