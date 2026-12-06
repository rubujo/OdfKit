using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace OdfKit.Compliance;
/// <summary>
/// Provides the OdfSchemaPatternValidator API.
/// 提供 OdfSchemaPatternValidator API。
/// </summary>

public static partial class OdfSchemaPatternValidator
{
    #region Data Types - Facets

    private static bool MatchesDataParameters(string dataType, IReadOnlyList<OdfSchemaDatatypeParameter> parameters, string value)
    {
        var enumerations = new List<string>();
        foreach (OdfSchemaDatatypeParameter parameter in parameters)
        {
            if (string.Equals(parameter.Name, "enumeration", StringComparison.Ordinal))
            {
                enumerations.Add(parameter.Value);
                continue;
            }

            if (!MatchesDataParameter(dataType, parameter.Name, parameter.Value, value))
            {
                return false;
            }
        }

        return enumerations.Count == 0 ||
            enumerations.Any(item => LiteralValuesEqual(dataType, value, item));
    }

    private static bool MatchesDataParameter(string dataType, string name, string parameterValue, string value)
    {
        switch (name)
        {
            case "minInclusive":
                return TryCompareFacetValues(dataType, value, parameterValue, out int minInclusiveComparison) && minInclusiveComparison >= 0;
            case "maxInclusive":
                return TryCompareFacetValues(dataType, value, parameterValue, out int maxInclusiveComparison) && maxInclusiveComparison <= 0;
            case "minExclusive":
                return TryCompareFacetValues(dataType, value, parameterValue, out int minExclusiveComparison) && minExclusiveComparison > 0;
            case "maxExclusive":
                return TryCompareFacetValues(dataType, value, parameterValue, out int maxExclusiveComparison) && maxExclusiveComparison < 0;
            case "length":
            case "minLength":
            case "maxLength":
                return MatchesLengthParameter(dataType, name, parameterValue, value);
            case "pattern":
                try
                {
                    return Regex.IsMatch(value, TranslateXmlSchemaPattern(parameterValue), RegexOptions.None, TimeSpan.FromSeconds(2));
                }
                catch (ArgumentException)
                {
                    return false;
                }
                catch (RegexMatchTimeoutException)
                {
                    return false;
                }
            case "enumeration":
                return string.Equals(value, parameterValue, StringComparison.Ordinal);
            default:
                return true;
        }
    }

    private static string TranslateXmlSchemaPattern(string pattern)
    {
        // XML Schema 的 ^ 與 $ 是一般字元，pattern 隱含完整字串比對。
        var translated = new StringBuilder(pattern.Length);
        int characterClassDepth = 0;
        for (int index = 0; index < pattern.Length; index++)
        {
            char character = pattern[index];
            if (character == '\\' && index + 1 < pattern.Length)
            {
                char escaped = pattern[index + 1];
                if (escaped is 'i' or 'c' or 'I' or 'C')
                {
                    // XML Schema 的 \i、\c 是名稱起始字元與名稱字元，.NET 沒有對應的跳脫序列。
                    translated.Append(TranslateNameCharacterClass(escaped, characterClassDepth > 0));
                    index++;
                    continue;
                }

                if (escaped == 's')
                {
                    translated.Append(characterClassDepth > 0 ? " \\t\\r\\n" : "[ \\t\\r\\n]");
                    index++;
                    continue;
                }

                if (escaped == 'S' && characterClassDepth == 0)
                {
                    translated.Append("[^ \\t\\r\\n]");
                    index++;
                    continue;
                }

                if (escaped == 'w' && characterClassDepth == 0)
                {
                    // XML Schema 規則運算式以 Unicode 純量值比對，需將合法 UTF-16 代理對視為非標點／分隔／控制字元。
                    translated.Append("(?:[\\uD800-\\uDBFF][\\uDC00-\\uDFFF]|[^\\p{P}\\p{Z}\\p{C}])");
                    index++;
                    continue;
                }

                if (escaped == 'W')
                {
                    // 排除 \p{Cs} 代理字元，避免字元類別內的 UTF-16 代理對被誤判為控制字元。
                    translated.Append(characterClassDepth > 0
                        ? "\\p{P}\\p{Z}\\p{Cc}\\p{Cf}\\p{Co}\\p{Cn}"
                        : "[\\p{P}\\p{Z}\\p{Cc}\\p{Cf}\\p{Co}\\p{Cn}]");
                    index++;
                    continue;
                }

                translated.Append(character);
                translated.Append(escaped);
                index++;
                continue;
            }
            if (character == '\\')
            {
                translated.Append(character);
                continue;
            }
            if (character == '[')
            {
                characterClassDepth++;
            }
            else if (character == ']' && characterClassDepth > 0)
            {
                characterClassDepth--;
            }
            else if (characterClassDepth == 0 && character == '.')
            {
                // .NET Regex 的 '.' 僅比對單一 UTF-16 code unit，需合併合法代理對為單一純量字元。
                translated.Append("(?:[\\uD800-\\uDBFF][\\uDC00-\\uDFFF]|[^\\r\\n\\uD800-\\uDFFF])");
                continue;
            }
            else if (characterClassDepth == 0 && character is '^' or '$')
            {
                translated.Append('\\');
            }
            translated.Append(character);
        }
        return "\\A(?:" + translated.ToString() + ")\\z";
    }

    // XML 1.0 第五版的 NameStartChar 與 NameChar（僅基本多文種平面；補充平面以代理字元表示，無法放入字元類別）。
    private const string NameStartRanges = ":A-Z_a-z\u00C0-\u00D6\u00D8-\u00F6\u00F8-\u02FF\u0370-\u037D\u037F-\u1FFF\u200C-\u200D\u2070-\u218F\u2C00-\u2FEF\u3001-\uD7FF\uF900-\uFDCF\uFDF0-\uFFFD";

    private const string NameCharRanges = NameStartRanges + "\\-.0-9\u00B7\u0300-\u036F\u203F-\u2040";

    private static string TranslateNameCharacterClass(char escape, bool insideCharacterClass)
    {
        string ranges = escape is 'i' or 'I' ? NameStartRanges : NameCharRanges;
        if (insideCharacterClass)
        {
            // 字元類別內無法巢狀取補集；\I、\C 在官方 schema 沒有出現，保留原跳脫讓正則失敗而不是靜默放行。
            return escape is 'i' or 'c' ? ranges : "\\" + escape;
        }

        return (escape is 'i' or 'c' ? "[" : "[^") + ranges + "]";
    }

    private static bool TryCompareFacetValues(string dataType, string value, string parameterValue, out int comparison)
    {
        if (dataType is "float" or "xsd:float" or "double" or "xsd:double")
        {
            if (!TryParseXmlFloatOrDouble(dataType, value, out double leftFloat) ||
                !TryParseXmlFloatOrDouble(dataType, parameterValue, out double rightFloat) ||
                double.IsNaN(leftFloat) ||
                double.IsNaN(rightFloat))
            {
                comparison = 0;
                return false;
            }

            comparison = leftFloat.CompareTo(rightFloat);
            return true;
        }

        if (TryCompareXmlDecimals(value, parameterValue, out int decimalComparison))
        {
            comparison = decimalComparison;
            return true;
        }

        DateTimeOffset leftDate;
        DateTimeOffset rightDate;
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out leftDate) &&
            DateTimeOffset.TryParse(parameterValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out rightDate))
        {
            comparison = leftDate.CompareTo(rightDate);
            return true;
        }

        comparison = string.CompareOrdinal(value, parameterValue);
        return true;
    }

    private static bool TryParseXmlFloatOrDouble(string dataType, string literal, out double number)
    {
        string normalized = NormalizeDatatypeWhitespace(dataType, literal);
        if (string.Equals(normalized, "NaN", StringComparison.Ordinal))
        {
            number = double.NaN;
            return true;
        }

        if (string.Equals(normalized, "INF", StringComparison.Ordinal))
        {
            number = double.PositiveInfinity;
            return true;
        }

        if (string.Equals(normalized, "-INF", StringComparison.Ordinal))
        {
            number = double.NegativeInfinity;
            return true;
        }

        const NumberStyles NumericStyles =
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        if (dataType is "float" or "xsd:float")
        {
            if (!float.TryParse(normalized, NumericStyles, CultureInfo.InvariantCulture, out float parsedFloat))
            {
                number = 0;
                return false;
            }

            number = parsedFloat;
            return true;
        }

        return double.TryParse(normalized, NumericStyles, CultureInfo.InvariantCulture, out number);
    }

    private static bool MatchesLengthParameter(string dataType, string name, string parameterValue, string value)
    {
        if (!TryParseXmlInteger(NormalizeDatatypeWhitespace("nonNegativeInteger", parameterValue), out BigInteger limit) || limit < BigInteger.Zero)
            return false;
        // XML Schema 1.0 對 QName/NOTATION 的長度限制視為符合，該用法已棄用。
        if (dataType is "QName" or "xsd:QName" or "NOTATION" or "xsd:NOTATION")
            return true;
        int length = GetDatatypeLength(dataType, value);
        return name switch
        {
            "length" => length == limit,
            "minLength" => length >= limit,
            "maxLength" => length <= limit,
            _ => false
        };
    }

    private static int GetDatatypeLength(string dataType, string value)
    {
        switch (dataType)
        {
            case "hexBinary":
            case "xsd:hexBinary":
                return value.Length / 2;
            case "base64Binary":
            case "xsd:base64Binary":
                int encodedLength = 0;
                int padding = 0;
                foreach (char character in value)
                {
                    if (character is ' ' or '\t' or '\r' or '\n')
                        continue;
                    encodedLength++;
                    if (character == '=')
                        padding++;
                }
                return encodedLength / 4 * 3 - padding;
            case "NMTOKENS":
            case "xsd:NMTOKENS":
            case "IDREFS":
            case "xsd:IDREFS":
            case "ENTITIES":
            case "xsd:ENTITIES":
                return SplitListTokens(value).Length;
            default:
                int length = 0;
                for (int index = 0; index < value.Length; index++)
                {
                    if (char.IsHighSurrogate(value[index]) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
                        index++;
                    length++;
                }
                return length;
        }
    }

    private static bool TryCompareXmlDecimals(string value, string parameterValue, out int comparison)
    {
        comparison = 0;
        if (!TryParseXmlDecimal(value, out BigInteger left, out int leftScale) ||
            !TryParseXmlDecimal(parameterValue, out BigInteger right, out int rightScale))
        {
            return false;
        }

        if (leftScale < rightScale)
        {
            left *= BigInteger.Pow(10, rightScale - leftScale);
        }
        else if (rightScale < leftScale)
        {
            right *= BigInteger.Pow(10, leftScale - rightScale);
        }

        comparison = left.CompareTo(right);
        return true;
    }

    private static bool TryParseXmlDecimal(string value, out BigInteger unscaledValue, out int scale)
    {
        unscaledValue = BigInteger.Zero;
        scale = 0;
        if (!IsXmlDecimal(value))
        {
            return false;
        }

        string text = value;
        bool isNegative = text[0] == '-';
        if (isNegative || text[0] == '+')
        {
            text = text.Substring(1);
        }

        int decimalPoint = text.IndexOf('.');
        if (decimalPoint >= 0)
        {
            scale = text.Length - decimalPoint - 1;
            text = text.Remove(decimalPoint, 1);
        }

        unscaledValue = BigInteger.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        if (isNegative)
        {
            unscaledValue = -unscaledValue;
        }

        return true;
    }

    internal static bool PatternMatchesElementName(
        OdfSchemaPatternDefinition pattern,
        XElement element,
        OdfSchemaSet schema)
    {
        var context = new OdfSchemaPatternMatchContext(schema);
        foreach (OdfSchemaPatternNode root in pattern.Roots)
        {
            if (PatternMatchesElementName(root, element, context))
            {
                return true;
            }
        }
        return false;
    }

    private static bool PatternMatchesElementName(
        OdfSchemaPatternNode node,
        XElement element,
        OdfSchemaPatternMatchContext context)
    {
        if (node.Kind == OdfSchemaPatternNodeKind.Ref)
        {
            if (string.IsNullOrWhiteSpace(node.ReferenceName) || !context.EnterReference(node.ReferenceName))
            {
                return false;
            }

            try
            {
                OdfSchemaPatternDefinition? pattern = context.Schema.FindPattern(node.ReferenceName);
                if (pattern == null)
                {
                    return false;
                }

                foreach (OdfSchemaPatternNode root in pattern.Roots)
                {
                    if (PatternMatchesElementName(root, element, context))
                    {
                        return true;
                    }
                }

                return false;
            }
            finally
            {
                context.LeaveReference(node.ReferenceName);
            }
        }

        if (node.Kind == OdfSchemaPatternNodeKind.Element)
        {
            if (string.IsNullOrEmpty(node.LocalName) && string.IsNullOrEmpty(node.NamespaceUri))
            {
                List<OdfSchemaPatternNode> nameClassNodes =
                    OdfSchemaPatternAttributeMatcher.GetNameClassNodes(node.Children);
                return nameClassNodes.Count > 0 &&
                    nameClassNodes.Any(child => MatchesNameClassNode(
                        child,
                        element.Name.NamespaceName,
                        element.Name.LocalName));
            }

            return string.Equals(node.NamespaceUri, element.Name.NamespaceName, StringComparison.Ordinal) &&
                string.Equals(node.LocalName, element.Name.LocalName, StringComparison.Ordinal);
        }

        if (node.Kind == OdfSchemaPatternNodeKind.Choice ||
            node.Kind == OdfSchemaPatternNodeKind.Group ||
            node.Kind == OdfSchemaPatternNodeKind.Interleave ||
            node.Kind == OdfSchemaPatternNodeKind.Optional ||
            node.Kind == OdfSchemaPatternNodeKind.ZeroOrMore ||
            node.Kind == OdfSchemaPatternNodeKind.OneOrMore)
        {
            foreach (OdfSchemaPatternNode child in node.Children)
            {
                if (PatternMatchesElementName(child, element, context))
                {
                    return true;
                }
            }
        }

        return false;
    }

    #endregion
}
