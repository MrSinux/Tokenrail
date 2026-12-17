using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tokenrail.Core.Spend;

/// <summary>The period spend is measured over, in the user's local time.</summary>
public enum SpendPeriod { Month, Today }

public enum SpendStatus
{
    Ok,
    /// <summary>No key stored for this provider: the source stays off and makes no calls.</summary>
    NoKey,
    /// <summary>The provider rejected the key (HTTP 401).</summary>
    Unauthorized,
    /// <summary>The key works but may not read usage (HTTP 403), e.g. not an Admin key.</summary>
    Forbidden,
    RateLimited,
    Offline,
    Timeout,
    /// <summary>The answer didn't look like the documented response.</summary>
    FormatChanged,
    Error,
}

/// <summary>Spend for one provider over one period.</summary>
/// <param name="SpentUsd">Cost in US dollars.</param>
/// <param name="Tokens">Input plus output tokens over the same period, if the provider reported them.</param>
/// <param name="From">Start of the period.</param>
/// <param name="DataAsOf">How fresh the provider says its numbers are, when it says.</param>
public sealed record SpendReading(decimal SpentUsd, long? Tokens, DateTimeOffset From, DateTimeOffset? DataAsOf);

public sealed record SpendSnapshot(SpendStatus Status, SpendReading? Reading, DateTimeOffset FetchedAt, string? Reason = null)
{
    public bool IsOk => Status == SpendStatus.Ok && Reading is not null;
}

/// <summary>A provider's read-only usage and cost reports.</summary>
public interface ISpendSource
{
    /// <summary>Stable id, also the settings key: "anthropic-api", "openai-api".</summary>
    string Id { get; }
    string DisplayName { get; }
    /// <summary>The only host this source calls, listed in the README.</summary>
    string Host { get; }
    Task<SpendSnapshot> ReadAsync(SpendPeriod period, CancellationToken cancel = default);
}

public static class SpendPeriods
{
    /// <summary>Local midnight today, or local midnight on the 1st of this month.</summary>
    public static DateTimeOffset Start(SpendPeriod period, DateTimeOffset nowLocal)
    {
        var d = nowLocal.Date;
        if (period == SpendPeriod.Month) d = new DateTime(d.Year, d.Month, 1);
        return new DateTimeOffset(d, nowLocal.Offset);
    }

    /// <summary>When the period that started at <paramref name="start"/> ends: the next midnight, or the 1st of next month.</summary>
    public static DateTimeOffset End(SpendPeriod period, DateTimeOffset start) =>
        period == SpendPeriod.Today ? start.AddDays(1) : start.AddMonths(1);

    public static string Label(SpendPeriod period) => period == SpendPeriod.Today ? "Today" : "This month";

    /// <summary>"1.42M", "386k", "950".</summary>
    public static string Tokens(long tokens) => tokens switch
    {
        >= 1_000_000_000 => (tokens / 1e9).ToString(tokens < 10_000_000_000 ? "0.##" : "0.#", System.Globalization.CultureInfo.InvariantCulture) + "B",
        >= 1_000_000 => (tokens / 1e6).ToString(tokens < 10_000_000 ? "0.##" : "0.#", System.Globalization.CultureInfo.InvariantCulture) + "M",
        >= 1_000 => Math.Round(tokens / 1e3).ToString(System.Globalization.CultureInfo.InvariantCulture) + "k",
        _ => tokens.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };
}

/// <summary>Turns HTTP failures into honest, key-free reasons.</summary>
public static partial class SpendErrors
{
    public static SpendSnapshot FromResponse(string provider, HttpStatusCode code, string? body, DateTimeOffset now)
    {
        var n = (int)code;
        return n switch
        {
            401 => new(SpendStatus.Unauthorized, null, now, $"{provider} rejected the key. Check it in Settings."),
            403 => new(SpendStatus.Forbidden, null, now, $"{provider} says this key can't read usage and cost. It needs to be an Admin key."),
            429 => new(SpendStatus.RateLimited, null, now, $"{provider} asked us to slow down. Will try again later."),
            404 => new(SpendStatus.FormatChanged, null, now, $"{provider}'s usage report wasn't found (HTTP 404).{Detail(body)}"),
            >= 500 => new(SpendStatus.Error, null, now, $"{provider} had a problem (HTTP {n}). Will try again later."),
            _ => new(SpendStatus.Error, null, now, $"{provider} refused the request (HTTP {n}).{Detail(body)}"),
        };
    }

    public static SpendSnapshot FromException(string provider, Exception ex, DateTimeOffset now) => ex switch
    {
        TaskCanceledException or TimeoutException => new(SpendStatus.Timeout, null, now, $"{provider} didn't answer in time. Will try again later."),
        HttpRequestException => new(SpendStatus.Offline, null, now, $"Can't reach {provider} right now. Check your connection."),
        JsonException or FormatException or InvalidOperationException or KeyNotFoundException
            => new(SpendStatus.FormatChanged, null, now, $"Couldn't read {provider}'s usage report."),
        _ => new(SpendStatus.Error, null, now, $"Reading {provider} failed ({Scrub(ex.Message)})."),
    };

    /// <summary>The provider's own error message, if the body has one, with anything key-like removed.</summary>
    private static string Detail(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object &&
                e.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
            {
                var text = Scrub(m.GetString() ?? "").Trim();
                if (text.Length > 140) text = text[..137].TrimEnd() + "...";
                return text.Length == 0 ? "" : $" It said: \"{text}\"";
            }
        }
        catch (JsonException) { }
        return "";
    }

    [GeneratedRegex(@"sk-[A-Za-z0-9_\-\*\.]{4,}")]
    private static partial Regex KeyLike();

    /// <summary>Removes anything that looks like an API key (masked or not) from text we might show.</summary>
    public static string Scrub(string text) => KeyLike().Replace(text, "[key]");
}
