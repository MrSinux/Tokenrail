using System.Globalization;
using System.Text;

namespace ClaudeUsageMeter.Core;

/// <summary>
/// Turns SVG path data into the WPF path mini-language. SVG allows compact forms WPF's parser
/// rejects or misreads ("-.23-.08", ".5.5", arc flags written together as "01", implicit
/// repeated commands), so each segment is re-emitted with its command letter and spaces.
/// </summary>
public static class SvgPath
{
    private static readonly Dictionary<char, int> ArgCount = new()
    {
        ['M'] = 2, ['L'] = 2, ['H'] = 1, ['V'] = 1, ['C'] = 6, ['S'] = 4, ['Q'] = 4, ['T'] = 2, ['A'] = 7, ['Z'] = 0,
    };

    /// <param name="d">SVG path data.</param>
    /// <param name="evenOdd">SVG fill-rule evenodd (WPF "F0") or nonzero ("F1").</param>
    public static string ToWpf(string d, bool evenOdd)
    {
        var sb = new StringBuilder(evenOdd ? "F0" : "F1");
        var i = 0;
        char cmd = '\0';
        while (true)
        {
            SkipSeparators(d, ref i);
            if (i >= d.Length) break;
            var c = d[i];
            if (char.IsLetter(c))
            {
                if (!ArgCount.ContainsKey(char.ToUpperInvariant(c)))
                    throw new FormatException($"Unsupported path command '{c}' at {i}.");
                cmd = c;
                i++;
                if (char.ToUpperInvariant(cmd) == 'Z')
                {
                    sb.Append(' ').Append(cmd);
                    continue;
                }
            }
            else if (cmd == '\0')
            {
                throw new FormatException("Path data must start with a command.");
            }
            else if (char.ToUpperInvariant(cmd) == 'Z')
            {
                throw new FormatException($"Numbers after Z at {i}.");
            }

            // One segment: the command letter, then its arguments.
            var upper = char.ToUpperInvariant(cmd);
            sb.Append(' ').Append(cmd);
            for (var a = 0; a < ArgCount[upper]; a++)
            {
                SkipSeparators(d, ref i);
                var token = upper == 'A' && a is 3 or 4 ? ReadFlag(d, ref i) : ReadNumber(d, ref i);
                sb.Append(' ').Append(token);
            }
            // SVG: extra coordinate pairs after a moveto are implicit linetos.
            if (upper == 'M') cmd = cmd == 'm' ? 'l' : 'L';
        }
        return sb.ToString();
    }

    private static void SkipSeparators(string d, ref int i)
    {
        while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
    }

    private static string ReadFlag(string d, ref int i)
    {
        if (i < d.Length && d[i] is '0' or '1') return d[i++].ToString();
        throw new FormatException($"Expected an arc flag at {i}.");
    }

    private static string ReadNumber(string d, ref int i)
    {
        var start = i;
        if (i < d.Length && d[i] is '+' or '-') i++;
        var digits = 0;
        while (i < d.Length && char.IsAsciiDigit(d[i])) { i++; digits++; }
        if (i < d.Length && d[i] == '.')
        {
            i++;
            while (i < d.Length && char.IsAsciiDigit(d[i])) { i++; digits++; }
        }
        if (digits == 0) throw new FormatException($"Expected a number at {start}.");
        if (i < d.Length && d[i] is 'e' or 'E')
        {
            var save = i;
            i++;
            if (i < d.Length && d[i] is '+' or '-') i++;
            var expDigits = 0;
            while (i < d.Length && char.IsAsciiDigit(d[i])) { i++; expDigits++; }
            if (expDigits == 0) i = save;
        }
        // Normalise (".5" -> "0.5") so every parser reads it the same way.
        return double.Parse(d.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture)
            .ToString("0.####", CultureInfo.InvariantCulture);
    }
}
