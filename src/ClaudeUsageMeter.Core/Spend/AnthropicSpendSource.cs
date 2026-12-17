using System.Globalization;
using System.Net;
using System.Text.Json;

namespace ClaudeUsageMeter.Core.Spend;

/// <summary>
/// Anthropic API spend from the Usage and Cost Analytics API (beta), read-only:
/// <c>GET /v1/organizations/analytics/cost</c> and <c>GET /v1/organizations/analytics/usage</c>.
/// Needs a Console Admin API key (sk-ant-admin01-...), which only an organization can create.
/// With no grouping and no time buckets each endpoint returns one row totalling the range.
/// Costs are decimal strings in cents ("41280.000000" is $412.80). Data refreshes within about
/// 4 hours (up to 24); each response says how fresh it is in data_refreshed_at.
/// Docs: platform.claude.com/docs/en/manage-claude/usage-cost-analytics-api
/// </summary>
public sealed class AnthropicSpendSource(HttpClient http, Func<string?> key, Func<DateTimeOffset>? clock = null) : ISpendSource
{
    public const string BaseUrl = "https://api.anthropic.com";
    public const string ApiVersion = "2026-10-21";
    public const string BetaHeader = "analytics-usage-cost-2026-08-24";
    private const int MaxPages = 10;

    public string Id => "anthropic-api";
    public string DisplayName => "Anthropic";
    public string Host => "api.anthropic.com";

    public async Task<SpendSnapshot> ReadAsync(SpendPeriod period, CancellationToken cancel = default)
    {
        var now = (clock ?? (() => DateTimeOffset.Now))();
        var k = key();
        if (string.IsNullOrWhiteSpace(k))
            return new SpendSnapshot(SpendStatus.NoKey, null, now, "Add an Anthropic Admin key in Settings to show API spend.");

        var from = SpendPeriods.Start(period, now);
        var query = "?starting_at=" + Uri.EscapeDataString(from.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        try
        {
            decimal cents = 0;
            DateTimeOffset? refreshed = null;
            string? page = null;
            for (var i = 0; i < MaxPages; i++)
            {
                var (code, body) = await GetAsync("/v1/organizations/analytics/cost" + query + PageParam(page), k.Trim(), cancel).ConfigureAwait(false);
                if (code != HttpStatusCode.OK) return SpendErrors.FromResponse(DisplayName, code, body, now);
                var parsed = ParseCost(body);
                cents += parsed.Cents;
                refreshed ??= parsed.RefreshedAt;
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
                    var (code, body) = await GetAsync("/v1/organizations/analytics/usage" + query + PageParam(page), k.Trim(), cancel).ConfigureAwait(false);
                    if (code != HttpStatusCode.OK) { sum = -1; break; }
                    var parsed = ParseUsage(body);
                    sum += parsed.Tokens;
                    page = parsed.NextPage;
                    if (page is null) break;
                }
                if (sum >= 0) tokens = sum;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception) { /* tokens are a nice-to-have; the cost already came back */ }

            return new SpendSnapshot(SpendStatus.Ok, new SpendReading(cents / 100m, tokens, from, refreshed), now);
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
        req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
        req.Headers.TryAddWithoutValidation("anthropic-version", ApiVersion);
        req.Headers.TryAddWithoutValidation("anthropic-beta", BetaHeader);
        using var resp = await http.SendAsync(req, cancel).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        return (resp.StatusCode, body);
    }

    /// <summary>Sums cost.amount (cents) over all rows. Public for tests.</summary>
    public static (decimal Cents, DateTimeOffset? RefreshedAt, string? NextPage) ParseCost(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        decimal cents = 0;
        foreach (var row in Rows(root))
        {
            if (!row.TryGetProperty("cost", out var cost) || cost.ValueKind != JsonValueKind.Object) continue;
            if (!cost.TryGetProperty("amount", out var amount)) continue;
            cents += amount.ValueKind switch
            {
                JsonValueKind.String => decimal.Parse(amount.GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture),
                JsonValueKind.Number => amount.GetDecimal(),
                _ => 0,
            };
        }
        return (cents, RefreshedAt(root), NextPage(root));
    }

    /// <summary>Sums usage.total_tokens over all rows. Public for tests.</summary>
    public static (long Tokens, DateTimeOffset? RefreshedAt, string? NextPage) ParseUsage(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        long tokens = 0;
        foreach (var row in Rows(root))
        {
            if (row.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
                usage.TryGetProperty("total_tokens", out var t) && t.ValueKind == JsonValueKind.Number)
                tokens += t.GetInt64();
        }
        return (tokens, RefreshedAt(root), NextPage(root));
    }

    private static IEnumerable<JsonElement> Rows(JsonElement root)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new FormatException("No data array in the report.");
        return data.EnumerateArray().ToList();
    }

    private static DateTimeOffset? RefreshedAt(JsonElement root) =>
        root.TryGetProperty("data_refreshed_at", out var r) && r.ValueKind == JsonValueKind.String &&
        DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    private static string? NextPage(JsonElement root) =>
        root.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True &&
        root.TryGetProperty("next_page", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;
}
