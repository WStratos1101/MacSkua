// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
using System.Globalization;
using System.Text;

namespace Skua.Core.Scripts.Gbot;

/// <summary>
/// Runtime variable store and expression resolver for <c>.gbot</c> scripts.
/// Supports <c>{PLAYERNAME}</c>, nested <c>[var]</c> references, and integer arithmetic (<c>+ - * /</c>).
/// </summary>
public sealed class GbotVars
{
    public Dictionary<string, string> Strings { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> Ints { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves <c>{PLAYERNAME}</c>, <c>[var]</c> (up to 5 passes), and simple integer arithmetic.
    /// </summary>
    public string Resolve(string? input, string playerName)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        string result = input.Replace("{PLAYERNAME}", playerName ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        for (int pass = 0; pass < 5; pass++)
        {
            if (!result.Contains('['))
                break;

            string prev = result;
            var sb = new StringBuilder(result.Length);
            int i = 0;
            while (i < result.Length)
            {
                int open = result.IndexOf('[', i);
                if (open < 0)
                {
                    sb.Append(result, i, result.Length - i);
                    break;
                }

                sb.Append(result, i, open - i);
                int close = result.IndexOf(']', open + 1);
                if (close < 0)
                {
                    sb.Append(result, open, result.Length - open);
                    break;
                }

                string key = result.Substring(open + 1, close - open - 1);
                if (Strings.TryGetValue(key, out string? sVal))
                {
                    sb.Append(sVal);
                }
                else if (Ints.TryGetValue(key, out int iVal))
                {
                    sb.Append(iVal.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    sb.Append('[').Append(key).Append(']');
                }

                i = close + 1;
            }

            result = sb.ToString();
            if (string.Equals(result, prev, StringComparison.Ordinal))
                break;
        }

        if (TryEvalSimpleMath(result, out long evaluated))
            return evaluated.ToString(CultureInfo.InvariantCulture);

        return result;
    }

    /// <summary>
    /// Resolves variables and normalizes curly apostrophes/quotes into straight ASCII quotes
    /// so item and monster names match AQW server strings reliably.
    /// </summary>
    public string ResolveName(string? input, string playerName)
    {
        return NormalizeName(Resolve(input, playerName));
    }

    public static string NormalizeName(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        return input
            .Replace('\u2018', '\'')
            .Replace('\u2019', '\'')
            .Replace('\u201C', '"')
            .Replace('\u201D', '"')
            .Trim();
    }

    public int ResolveInt(string? input, string playerName, int fallback = 0)
    {
        string resolved = Resolve(input, playerName).Trim();
        return int.TryParse(resolved, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            ? v
            : fallback;
    }

    /// <summary>
    /// Evaluates pure integer expressions containing <c>+</c>, <c>-</c>, <c>*</c>, <c>/</c>
    /// (with standard multiplication/division precedence).
    /// </summary>
    public static bool TryEvalSimpleMath(string expr, out long value)
    {
        value = 0;
        string s = expr.Trim();
        if (s.Length < 3)
            return false;

        bool hasOp = false;
        for (int idx = 0; idx < s.Length; idx++)
        {
            char c = s[idx];
            if (c is >= '0' and <= '9' or ' ')
                continue;
            if (c is '+' or '-' or '*' or '/')
            {
                if (idx > 0)
                    hasOp = true;
                continue;
            }
            return false;
        }

        if (!hasOp)
            return false;

        var numbers = new List<long>();
        var ops = new List<char>();
        int i = 0;
        bool expectNumber = true;

        while (i < s.Length)
        {
            if (s[i] == ' ')
            {
                i++;
                continue;
            }

            if (expectNumber)
            {
                int start = i;
                if (s[i] == '-')
                    i++;
                int digitsStart = i;
                while (i < s.Length && s[i] is >= '0' and <= '9')
                    i++;
                if (i == digitsStart)
                    return false;
                if (!long.TryParse(s.AsSpan(start, i - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out long n))
                    return false;
                numbers.Add(n);
                expectNumber = false;
            }
            else
            {
                char op = s[i++];
                if (op is not ('+' or '-' or '*' or '/'))
                    return false;
                ops.Add(op);
                expectNumber = true;
            }
        }

        if (expectNumber || numbers.Count != ops.Count + 1)
            return false;

        // First pass: * and /
        var reducedNums = new List<long> { numbers[0] };
        var reducedOps = new List<char>();
        for (int k = 0; k < ops.Count; k++)
        {
            char op = ops[k];
            long rhs = numbers[k + 1];
            if (op == '*')
            {
                reducedNums[^1] = checked(reducedNums[^1] * rhs);
            }
            else if (op == '/')
            {
                if (rhs == 0)
                    return false;
                reducedNums[^1] /= rhs;
            }
            else
            {
                reducedOps.Add(op);
                reducedNums.Add(rhs);
            }
        }

        // Second pass: + and -
        long acc = reducedNums[0];
        for (int k = 0; k < reducedOps.Count; k++)
        {
            acc = reducedOps[k] == '+' ? checked(acc + reducedNums[k + 1]) : checked(acc - reducedNums[k + 1]);
        }

        value = acc;
        return true;
    }
}
