using System.Globalization;

namespace ClaudeUsageMeter.Core;

/// <summary>
/// Reads an amount typed into Settings (a budget in dollars, a ringgit rate). Accepts "20", "20.50",
/// "$1,200", "RM 4.45" and a decimal comma ("4,45"); a comma followed by exactly three digits is a
/// thousands separator ("1,000").
/// </summary>
public static class AmountInput
{
    /// <summary>
    /// True when the text is empty (value null: not set) or a number within (0, max].
    /// Zero counts as "not set". False, with a short reason, for anything else.
    /// </summary>
    public static bool TryParse(string? text, decimal max, out decimal? value, out string? problem)
    {
        value = null;
        problem = null;
        var t = (text ?? "").Trim();
        foreach (var prefix in new[] { "US$", "USD", "RM", "MYR", "$" })
            if (t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { t = t[prefix.Length..].Trim(); break; }
        t = t.Replace(" ", "").Replace(" ", "");
        if (t.Length == 0) return true;

        var lastComma = t.LastIndexOf(',');
        var lastDot = t.LastIndexOf('.');
        if (lastComma >= 0 && lastDot >= 0)
        {
            // Both: whichever comes last is the decimal point.
            t = lastDot > lastComma ? t.Replace(",", "") : t.Replace(".", "").Replace(',', '.');
        }
        else if (lastComma >= 0)
        {
            var digitsAfter = t.Length - lastComma - 1;
            var commas = t.Count(c => c == ',');
            t = digitsAfter == 3 || commas > 1 ? t.Replace(",", "") : t.Replace(',', '.');
        }

        if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
        {
            problem = "Type a number, like 20 or 20.50.";
            return false;
        }
        if (v == 0) return true;
        if (v > max)
        {
            problem = "That's more than " + max.ToString("#,0", CultureInfo.InvariantCulture) + ".";
            return false;
        }
        value = Math.Round(v, 4);
        return true;
    }

    /// <summary>How a stored amount shows in its box: "20", "20.5", "4.45".</summary>
    public static string Format(decimal? value) =>
        value is { } v ? v.ToString("0.####", CultureInfo.InvariantCulture) : "";
}
