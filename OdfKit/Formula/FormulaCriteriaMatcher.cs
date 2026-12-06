using System.Globalization;
using System;
using OdfKit.DOM;
using OdfKit.Formula.AST;

namespace OdfKit.Formula;

internal class CriteriaMatcher
{
    private readonly string? _op;
    private readonly object _operand;
    private readonly bool _hasWildcard;

    public CriteriaMatcher(object criteria)
    {
        if (criteria is string strCriteria)
        {
            strCriteria = strCriteria.Trim();
            if (strCriteria.StartsWith("<=", System.StringComparison.Ordinal))
            { _op = "<="; _operand = ParseOperand(strCriteria.Substring(2)); }
            else if (strCriteria.StartsWith(">=", System.StringComparison.Ordinal))
            { _op = ">="; _operand = ParseOperand(strCriteria.Substring(2)); }
            else if (strCriteria.StartsWith("<>", System.StringComparison.Ordinal))
            { _op = "<>"; _operand = ParseOperand(strCriteria.Substring(2)); }
            else if (global::OdfKit.Internal.OdfStringHelper.StartsWith(strCriteria, '<'))
            { _op = "<"; _operand = ParseOperand(strCriteria.Substring(1)); }
            else if (global::OdfKit.Internal.OdfStringHelper.StartsWith(strCriteria, '>'))
            { _op = ">"; _operand = ParseOperand(strCriteria.Substring(1)); }
            else if (global::OdfKit.Internal.OdfStringHelper.StartsWith(strCriteria, '='))
            { _op = "="; _operand = ParseOperand(strCriteria.Substring(1)); }
            else
            {
                _op = "=";
                _operand = ParseOperand(strCriteria);
            }
        }
        else
        {
            _op = "=";
            _operand = criteria;
        }

        _hasWildcard = (_op is "=" or "<>") &&
            _operand is string pattern &&
            ContainsWildcardSyntax(pattern);
    }

    private static object ParseOperand(string val)
    {
        if (double.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out double num))
            return num;
        if (bool.TryParse(val, out bool b))
            return b;
        return val;
    }

    /// <summary>
    /// 若條件為純數值等號比對（<c>=</c> 且運算元為 <see cref="double"/>），傳回該門檻值。
    /// </summary>
    internal bool TryGetNumericEqualityCriterion(out double value)
    {
        if (_op == "=" && _operand is double numericOperand)
        {
            value = numericOperand;
            return true;
        }

        value = 0;
        return false;
    }

    public bool Matches(object cellVal)
    {
        if (cellVal == null || cellVal is OdfFormulaError)
            return false;

        if (_hasWildcard && _operand is string wildcardPattern)
        {
            if (cellVal is not string cellText)
                return _op == "<>";

            bool matched = MatchesWildcard(cellText, wildcardPattern);
            return _op == "=" ? matched : !matched;
        }

        int comp = Compare(cellVal, _operand);

        return _op switch
        {
            "=" => comp == 0,
            "<" => comp < 0,
            ">" => comp > 0,
            "<=" => comp <= 0,
            ">=" => comp >= 0,
            "<>" => comp != 0,
            _ => false
        };
    }

    private static int Compare(object val1, object val2)
    {
        if (val1 is double d1 && val2 is double d2)
            return d1.CompareTo(d2);
        if (val1 is bool b1 && val2 is bool b2)
            return b1.CompareTo(b2);

        if (double.TryParse(val1.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double n1) &&
            double.TryParse(val2.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double n2))
        {
            return n1.CompareTo(n2);
        }

        return string.Compare(val1.ToString(), val2.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsWildcardSyntax(string pattern)
    {
        for (int i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] is '*' or '?' or '~')
                return true;
        }

        return false;
    }

    private static bool MatchesWildcard(string text, string pattern)
    {
        int ti = 0;
        int pi = 0;
        int starPi = -1;
        int starTi = 0;

        while (ti < text.Length)
        {
            if (pi < pattern.Length && pattern[pi] == '*')
            {
                starPi = pi++;
                starTi = ti;
            }
            else if (pi < pattern.Length && pattern[pi] == '?')
            {
                pi++;
                ti++;
            }
            else if (pi + 1 < pattern.Length && pattern[pi] == '~')
            {
                if (char.ToUpperInvariant(text[ti]) == char.ToUpperInvariant(pattern[pi + 1]))
                {
                    pi += 2;
                    ti++;
                }
                else if (starPi >= 0)
                {
                    pi = starPi + 1;
                    ti = ++starTi;
                }
                else
                {
                    return false;
                }
            }
            else if (pi < pattern.Length &&
                char.ToUpperInvariant(text[ti]) == char.ToUpperInvariant(pattern[pi]))
            {
                pi++;
                ti++;
            }
            else if (starPi >= 0)
            {
                pi = starPi + 1;
                ti = ++starTi;
            }
            else
            {
                return false;
            }
        }

        while (pi < pattern.Length && pattern[pi] == '*')
            pi++;

        return pi == pattern.Length;
    }
}
