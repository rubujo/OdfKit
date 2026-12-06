using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OdfKit.Core;

namespace OdfKit.Compliance;

/// <summary>
/// Validates MathML elements against W3C MathML 2.0/3.0 structural, namespace, arity, and datatype rules.
/// 依 W3C MathML 2.0／3.0 結構、命名空間、元數與型別規則驗證 MathML 元素。
/// </summary>
internal static class OdfMathMlValidator
{
    internal const string MathMlNamespace = "http://www.w3.org/1998/Math/MathML";
    internal const string MathMlRuleId = "ODF3151";
    private const int MaxDepth = 256;

    private static readonly Regex s_lengthRegex = new(
        @"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:em|ex|px|in|cm|mm|pt|pc|%)?$",
        RegexOptions.CultureInvariant);

    private static readonly Regex s_mpaddedLengthRegex = new(
        @"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)\s*(?:%?\s*(?:width|height|depth)|em|ex|px|in|cm|mm|pt|pc|%)?$",
        RegexOptions.CultureInvariant);

    private static readonly Regex s_hexColorRegex = new(
        @"^#(?:[0-9A-Fa-f]{3}|[0-9A-Fa-f]{6})$",
        RegexOptions.CultureInvariant);

    private static readonly Regex s_scriptLevelRegex = new(
        @"^[+-]?[0-9]+$",
        RegexOptions.CultureInvariant);

    private static readonly Regex s_positiveIntRegex = new(
        @"^[1-9][0-9]*$",
        RegexOptions.CultureInvariant);

    private static readonly HashSet<string> s_namedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        "aqua", "black", "blue", "fuchsia", "gray", "green", "lime", "maroon",
        "navy", "olive", "purple", "red", "silver", "teal", "white", "yellow",
        "orange", "transparent"
    };

    private static readonly HashSet<string> s_namedSpaces = new(StringComparer.Ordinal)
    {
        "veryverythinmathspace",
        "verythinmathspace",
        "thinmathspace",
        "mediummathspace",
        "thickmathspace",
        "verythickmathspace",
        "veryverythickmathspace",
        "negativeveryverythinmathspace",
        "negativeverythinmathspace",
        "negativethinmathspace",
        "negativemediummathspace",
        "negativethickmathspace",
        "negativeverythickmathspace",
        "negativeveryverythickmathspace"
    };

    private static readonly HashSet<string> s_mathMl3OnlyElements = new(StringComparer.Ordinal)
    {
        "mstack", "mlongdiv", "msgroup", "msrow", "mscarries", "mscarry", "msline",
        "cs", "cbytes", "share", "bind"
    };

    private static readonly HashSet<string> s_presentationTokenElements = new(StringComparer.Ordinal)
    {
        "mi", "mn", "mo", "mtext", "ms"
    };

    private static readonly HashSet<string> s_textAllowedElements = new(StringComparer.Ordinal)
    {
        "mi", "mn", "mo", "mtext", "ms",
        "annotation", "annotation-xml",
        "cn", "ci", "csymbol", "cs", "cbytes"
    };

    private static readonly HashSet<string> s_emptyElements = new(StringComparer.Ordinal)
    {
        // Presentation empty elements
        "mspace", "mglyph", "none", "mprescripts", "maligngroup", "malignmark", "msline",
        // Content empty tokens & structural markers
        "sep", "share",
        // Arithmetic, algebra & logic
        "quotient", "factorial", "divide", "max", "min", "minus", "plus", "power", "rem", "times", "root", "gcd",
        "and", "or", "xor", "not", "implies", "forall", "exists", "abs", "conjugate", "arg", "real", "imaginary",
        "lcm", "floor", "ceiling",
        // Functions & relations
        "inverse", "compose", "ident", "domain", "codomain", "image",
        "eq", "neq", "gt", "lt", "geq", "leq", "equivalent", "approx", "factorof",
        // Calculus, vector & sets
        "int", "diff", "partialdiff", "divergence", "grad", "curl", "laplacian",
        "union", "intersect", "in", "notin", "subset", "prsubset", "notsubset", "notprsubset",
        "setdiff", "card", "cartesianproduct",
        // Sequences & series
        "sum", "product", "limit", "tendsto",
        // Elementary classical functions
        "exp", "ln", "log",
        "sin", "cos", "tan", "sec", "csc", "cot",
        "sinh", "cosh", "tanh", "sech", "csch", "coth",
        "arcsin", "arccos", "arctan", "arccsc", "arcsec", "arccot",
        "arcsinh", "arccosh", "arctanh", "arccsch", "arcsech", "arccoth",
        // Statistics & linear algebra
        "mean", "sdev", "variance", "median", "mode", "moment",
        "determinant", "transpose", "selector", "vectorproduct", "scalarproduct", "outerproduct",
        // Constant symbols
        "integers", "reals", "rationals", "naturalnumbers", "complexes", "primes",
        "exponentiale", "imaginaryi", "notanumber", "true", "false", "emptyset",
        "pi", "eulergamma", "infinity"
    };

    private static readonly Dictionary<string, int> s_exactArityElements = new(StringComparer.Ordinal)
    {
        ["mfrac"] = 2,
        ["mroot"] = 2,
        ["msub"] = 2,
        ["msup"] = 2,
        ["munder"] = 2,
        ["mover"] = 2,
        ["msubsup"] = 3,
        ["munderover"] = 3,
        ["degree"] = 1,
        ["logbase"] = 1,
        ["domainofapplication"] = 1,
        ["momentabout"] = 1,
        ["piece"] = 2,
        ["otherwise"] = 1,
        ["interval"] = 2,
        ["fn"] = 1
    };

    private static readonly HashSet<string> s_generalContainerElements = new(StringComparer.Ordinal)
    {
        "math", "mrow", "mstyle", "merror", "mpadded", "mphantom", "mfenced", "menclose", "msqrt",
        "mtd", "mstack", "msgroup", "msrow", "mscarries", "mscarry",
        "set", "list", "vector", "matrixrow"
    };

    private static readonly HashSet<string> s_minOneChildElements = new(StringComparer.Ordinal)
    {
        "maction", "apply", "bind", "bvar", "condition", "lowlimit", "uplimit", "lambda", "reln", "cerror"
    };

    private static readonly HashSet<string> s_knownElements = BuildKnownElements();

    private static readonly HashSet<string> s_globalAttributes = new(StringComparer.Ordinal)
    {
        "id", "xref", "class", "style", "href",
        "mathcolor", "mathbackground", "color", "background",
        "other", "dir"
    };

    private static readonly HashSet<string> s_tokenStyleAttributes = new(StringComparer.Ordinal)
    {
        "mathvariant", "mathsize", "fontfamily", "fontweight", "fontstyle", "fontsize", "dir"
    };

    private static readonly HashSet<string> s_operatorAttributes = new(StringComparer.Ordinal)
    {
        "form", "fence", "separator", "lspace", "rspace", "stretchy", "symmetric",
        "maxsize", "minsize", "largeop", "movablelimits", "accent",
        "linebreak", "lineleading", "linebreakstyle", "linebreakmultchar",
        "indentalign", "indentshift", "indenttarget",
        "indentalignfirst", "indentshiftfirst", "indentalignlast", "indentshiftlast"
    };

    private static readonly HashSet<string> s_mathRootAttributes = new(StringComparer.Ordinal)
    {
        "display", "mode", "overflow", "alttext", "altimg", "altimg-width", "altimg-height",
        "altimg-valign", "macros", "maxwidth", "cdgroup", "baseline", "type", "name",
        "scriptlevel", "displaystyle", "scriptsizemultiplier", "scriptminsize",
        "infixlinebreakstyle", "decimalpoint",
        "veryverythinmathspace", "verythinmathspace", "thinmathspace", "mediummathspace",
        "thickmathspace", "verythickmathspace", "veryverythickmathspace"
    };

    private static readonly HashSet<string> s_mstyleAttributes = BuildMstyleAttributes();

    private static readonly Dictionary<string, HashSet<string>> s_elementAttributes = BuildElementAttributes();

    /// <summary>
    /// Validates a <c>math:math</c> root element and its descendants against MathML rules.
    /// 依據 MathML 規則驗證 <c>math:math</c> 根元素及其子孫節點。
    /// </summary>
    internal static void Validate(
        XElement mathRoot,
        string? packagePath,
        OdfComplianceProfile profile,
        OdfVersion odfVersion,
        OdfPolicyRule rule,
        List<OdfValidationIssue> issues)
    {
        if (mathRoot is null || profile is null || rule is null || issues is null)
        {
            return;
        }

        if (mathRoot.Name.NamespaceName != MathMlNamespace || mathRoot.Name.LocalName != "math")
        {
            AddIssue(
                rule.DefaultSeverity,
                $"MathML root element must be '{{{MathMlNamespace}}}math' instead of '{{{mathRoot.Name.NamespaceName}}}{mathRoot.Name.LocalName}'.",
                packagePath,
                "/" + mathRoot.Name.LocalName,
                profile.Id,
                issues);
            return;
        }

        bool allowMathMl3 = odfVersion is OdfVersion.Odf14 or OdfVersion.Unknown;
        ValidateMathElement(mathRoot, "/" + FormatElementStep(mathRoot), parentLocalName: null, depth: 0, allowMathMl3, packagePath, profile.Id, rule.DefaultSeverity, issues);
    }

    private static void ValidateMathElement(
        XElement element,
        string xPath,
        string? parentLocalName,
        int depth,
        bool allowMathMl3,
        string? packagePath,
        string profileId,
        OdfIssueSeverity severity,
        List<OdfValidationIssue> issues)
    {
        if (depth > MaxDepth)
        {
            AddIssue(
                severity,
                $"MathML nesting depth exceeds the supported limit ({MaxDepth}).",
                packagePath,
                xPath,
                profileId,
                issues);
            return;
        }

        if (element.Name.NamespaceName != MathMlNamespace)
        {
            AddIssue(
                severity,
                $"Element '{{{element.Name.NamespaceName}}}{element.Name.LocalName}' is not in the MathML namespace '{MathMlNamespace}'.",
                packagePath,
                xPath,
                profileId,
                issues);
            return;
        }

        string localName = element.Name.LocalName;
        if (!s_knownElements.Contains(localName))
        {
            AddIssue(
                severity,
                $"Element 'math:{localName}' is not a recognized MathML element.",
                packagePath,
                xPath,
                profileId,
                issues);
            return;
        }

        if (!allowMathMl3 && s_mathMl3OnlyElements.Contains(localName))
        {
            AddIssue(
                severity,
                $"MathML 3.0 element 'math:{localName}' is not valid in ODF versions prior to 1.4.",
                packagePath,
                xPath,
                profileId,
                issues);
            return;
        }

        ValidateParentPlacement(localName, parentLocalName, xPath, packagePath, profileId, severity, issues);
        ValidateAttributes(element, localName, xPath, packagePath, profileId, severity, issues);
        ValidateTextContent(element, localName, xPath, packagePath, profileId, severity, issues);

        List<XElement> children = new();
        foreach (XElement child in element.Elements())
        {
            children.Add(child);
        }

        ValidateContentModel(localName, children, xPath, packagePath, profileId, severity, issues);

        if (localName == "annotation-xml")
        {
            ValidateAnnotationXmlChildren(element, xPath, depth + 1, allowMathMl3, packagePath, profileId, severity, issues);
            return;
        }

        foreach (XElement child in children)
        {
            ValidateMathElement(
                child,
                xPath + "/" + FormatElementStep(child),
                localName,
                depth + 1,
                allowMathMl3,
                packagePath,
                profileId,
                severity,
                issues);
        }
    }

    private static void ValidateAnnotationXmlChildren(
        XElement container,
        string containerXPath,
        int depth,
        bool allowMathMl3,
        string? packagePath,
        string profileId,
        OdfIssueSeverity severity,
        List<OdfValidationIssue> issues)
    {
        if (depth > MaxDepth)
        {
            AddIssue(
                severity,
                $"MathML annotation-xml nesting depth exceeds the supported limit ({MaxDepth}).",
                packagePath,
                containerXPath,
                profileId,
                issues);
            return;
        }

        foreach (XElement child in container.Elements())
        {
            string childPath = containerXPath + "/" + FormatElementStep(child);
            if (child.Name.NamespaceName == MathMlNamespace)
            {
                ValidateMathElement(child, childPath, parentLocalName: null, depth, allowMathMl3, packagePath, profileId, severity, issues);
            }
            else
            {
                ValidateAnnotationXmlChildren(child, childPath, depth + 1, allowMathMl3, packagePath, profileId, severity, issues);
            }
        }
    }

    private static void ValidateParentPlacement(
        string localName,
        string? parentLocalName,
        string xPath,
        string? packagePath,
        string profileId,
        OdfIssueSeverity severity,
        List<OdfValidationIssue> issues)
    {
        string? requiredParents = localName switch
        {
            "none" or "mprescripts" => "mmultiscripts",
            "sep" => "cn",
            "mtr" or "mlabeledtr" => "mtable",
            "mtd" => "mtr or mlabeledtr",
            "annotation" or "annotation-xml" => "semantics",
            "piece" or "otherwise" => "piecewise",
            "matrixrow" => "matrix",
            _ => null
        };

        if (requiredParents is null)
        {
            return;
        }

        bool valid = localName switch
        {
            "none" or "mprescripts" => parentLocalName == "mmultiscripts",
            "sep" => parentLocalName == "cn",
            "mtr" or "mlabeledtr" => parentLocalName == "mtable",
            "mtd" => parentLocalName is "mtr" or "mlabeledtr",
            "annotation" or "annotation-xml" => parentLocalName == "semantics",
            "piece" or "otherwise" => parentLocalName == "piecewise",
            "matrixrow" => parentLocalName == "matrix",
            _ => true
        };

        if (!valid)
        {
            AddIssue(
                severity,
                $"MathML element 'math:{localName}' is only valid as a child of '{requiredParents}'.",
                packagePath,
                xPath,
                profileId,
                issues);
        }
    }

    private static void ValidateTextContent(
        XElement element,
        string localName,
        string xPath,
        string? packagePath,
        string profileId,
        OdfIssueSeverity severity,
        List<OdfValidationIssue> issues)
    {
        if (s_textAllowedElements.Contains(localName))
        {
            return;
        }

        foreach (XNode node in element.Nodes())
        {
            if (node is XText textNode && !string.IsNullOrWhiteSpace(textNode.Value))
            {
                AddIssue(
                    severity,
                    $"MathML element 'math:{localName}' cannot directly contain character data '{textNode.Value.Trim()}'.",
                    packagePath,
                    xPath,
                    profileId,
                    issues);
                return;
            }
        }
    }

    private static void ValidateContentModel(
        string localName,
        List<XElement> children,
        string xPath,
        string? packagePath,
        string profileId,
        OdfIssueSeverity severity,
        List<OdfValidationIssue> issues)
    {
        if (s_emptyElements.Contains(localName) || localName is "annotation" or "cs" or "cbytes")
        {
            if (children.Count != 0)
            {
                AddIssue(
                    severity,
                    $"MathML element 'math:{localName}' must be empty, but contains {children.Count} child element(s).",
                    packagePath,
                    xPath,
                    profileId,
                    issues);
            }

            return;
        }

        if (s_presentationTokenElements.Contains(localName))
        {
            foreach (XElement child in children)
            {
                if (child.Name.NamespaceName != MathMlNamespace ||
                    child.Name.LocalName is not ("mglyph" or "malignmark"))
                {
                    AddIssue(
                        severity,
                        $"MathML token element 'math:{localName}' cannot contain child element '{{{child.Name.NamespaceName}}}{child.Name.LocalName}'.",
                        packagePath,
                        xPath,
                        profileId,
                        issues);
                    return;
                }
            }

            return;
        }

        if (localName == "cn")
        {
            foreach (XElement child in children)
            {
                if (child.Name.NamespaceName != MathMlNamespace ||
                    child.Name.LocalName is not ("sep" or "mglyph" or "malignmark"))
                {
                    AddIssue(
                        severity,
                        $"MathML element 'math:cn' cannot contain child element '{{{child.Name.NamespaceName}}}{child.Name.LocalName}'.",
                        packagePath,
                        xPath,
                        profileId,
                        issues);
                    return;
                }
            }

            return;
        }

        if (s_exactArityElements.TryGetValue(localName, out int expectedCount))
        {
            if (children.Count != expectedCount)
            {
                AddIssue(
                    severity,
                    $"MathML element 'math:{localName}' requires exactly {expectedCount} child element(s), but found {children.Count}.",
                    packagePath,
                    xPath,
                    profileId,
                    issues);
            }

            return;
        }

        if (s_minOneChildElements.Contains(localName))
        {
            if (children.Count == 0)
            {
                AddIssue(
                    severity,
                    $"MathML element 'math:{localName}' requires at least 1 child element.",
                    packagePath,
                    xPath,
                    profileId,
                    issues);
            }

            return;
        }

        switch (localName)
        {
            case "mlongdiv":
                if (children.Count < 3)
                {
                    AddIssue(
                        severity,
                        $"MathML element 'math:mlongdiv' requires at least 3 child elements, but found {children.Count}.",
                        packagePath,
                        xPath,
                        profileId,
                        issues);
                }
                return;

            case "declare":
                if (children.Count is < 1 or > 2)
                {
                    AddIssue(
                        severity,
                        $"MathML element 'math:declare' requires 1 or 2 child elements, but found {children.Count}.",
                        packagePath,
                        xPath,
                        profileId,
                        issues);
                }
                return;

            case "mmultiscripts":
                ValidateMmultiscripts(children, xPath, packagePath, profileId, severity, issues);
                return;

            case "mtable":
                foreach (XElement child in children)
                {
                    if (child.Name.NamespaceName != MathMlNamespace ||
                        child.Name.LocalName is not ("mtr" or "mlabeledtr"))
                    {
                        AddIssue(
                            severity,
                            $"MathML element 'math:mtable' can only contain 'mtr' or 'mlabeledtr' children, found '{child.Name.LocalName}'.",
                            packagePath,
                            xPath,
                            profileId,
                            issues);
                        return;
                    }
                }
                return;

            case "mtr":
            case "mlabeledtr":
                if (localName == "mlabeledtr" && children.Count == 0)
                {
                    AddIssue(
                        severity,
                        "MathML element 'math:mlabeledtr' requires at least 1 'mtd' child element.",
                        packagePath,
                        xPath,
                        profileId,
                        issues);
                    return;
                }

                foreach (XElement child in children)
                {
                    if (child.Name.NamespaceName != MathMlNamespace || child.Name.LocalName != "mtd")
                    {
                        AddIssue(
                            severity,
                            $"MathML element 'math:{localName}' can only contain 'mtd' children, found '{child.Name.LocalName}'.",
                            packagePath,
                            xPath,
                            profileId,
                            issues);
                        return;
                    }
                }
                return;

            case "semantics":
                ValidateSemantics(children, xPath, packagePath, profileId, severity, issues);
                return;

            case "piecewise":
                ValidatePiecewise(children, xPath, packagePath, profileId, severity, issues);
                return;

            case "matrix":
                foreach (XElement child in children)
                {
                    if (child.Name.NamespaceName != MathMlNamespace || child.Name.LocalName != "matrixrow")
                    {
                        AddIssue(
                            severity,
                            $"MathML element 'math:matrix' can only contain 'matrixrow' children, found '{child.Name.LocalName}'.",
                            packagePath,
                            xPath,
                            profileId,
                            issues);
                        return;
                    }
                }
                return;

            case "ci":
            case "csymbol":
            case "annotation-xml":
                return;

            default:
                if (s_generalContainerElements.Contains(localName))
                {
                    return;
                }

                return;
        }
    }

    private static void ValidateMmultiscripts(
        List<XElement> children,
        string xPath,
        string? packagePath,
        string profileId,
        OdfIssueSeverity severity,
        List<OdfValidationIssue> issues)
    {
        if (children.Count == 0)
        {
            AddIssue(
                severity,
                "MathML element 'math:mmultiscripts' requires a base expression as its first child.",
                packagePath,
                xPath,
                profileId,
                issues);
            return;
        }

        XElement first = children[0];
        if (first.Name.NamespaceName == MathMlNamespace &&
            first.Name.LocalName is "mprescripts" or "none")
        {
            AddIssue(
                severity,
                $"MathML element 'math:mmultiscripts' cannot use '{first.Name.LocalName}' as its base expression.",
                packagePath,
                xPath,
                profileId,
                issues);
            return;
        }

        int mprescriptsIndex = -1;
        for (int index = 1; index < children.Count; index++)
        {
            XElement child = children[index];
            if (child.Name.NamespaceName == MathMlNamespace && child.Name.LocalName == "mprescripts")
            {
                if (mprescriptsIndex >= 0)
                {
                    AddIssue(
                        severity,
                        "MathML element 'math:mmultiscripts' cannot contain more than one 'mprescripts' separator.",
                        packagePath,
                        xPath,
                        profileId,
                        issues);
                    return;
                }

                mprescriptsIndex = index;
            }
        }

        int postScriptCount = (mprescriptsIndex >= 0 ? mprescriptsIndex : children.Count) - 1;
        if (postScriptCount % 2 != 0)
        {
            AddIssue(
                severity,
                $"MathML element 'math:mmultiscripts' post-script arguments must appear in (subscript, superscript) pairs, but found {postScriptCount}.",
                packagePath,
                xPath,
                profileId,
                issues);
            return;
        }

        if (mprescriptsIndex >= 0)
        {
            int preScriptCount = children.Count - mprescriptsIndex - 1;
            if (preScriptCount % 2 != 0)
            {
                AddIssue(
                    severity,
                    $"MathML element 'math:mmultiscripts' pre-script arguments after 'mprescripts' must appear in (subscript, superscript) pairs, but found {preScriptCount}.",
                    packagePath,
                    xPath,
                    profileId,
                    issues);
            }
        }
    }

    private static void ValidateSemantics(
        List<XElement> children,
        string xPath,
        string? packagePath,
        string profileId,
        OdfIssueSeverity severity,
        List<OdfValidationIssue> issues)
    {
        if (children.Count == 0)
        {
            AddIssue(
                severity,
                "MathML element 'math:semantics' requires a primary expression child.",
                packagePath,
                xPath,
                profileId,
                issues);
            return;
        }

        XElement first = children[0];
        if (first.Name.NamespaceName == MathMlNamespace &&
            first.Name.LocalName is "annotation" or "annotation-xml")
        {
            AddIssue(
                severity,
                $"MathML element 'math:semantics' must begin with an expression child, not '{first.Name.LocalName}'.",
                packagePath,
                xPath,
                profileId,
                issues);
            return;
        }

        for (int index = 1; index < children.Count; index++)
        {
            XElement child = children[index];
            if (child.Name.NamespaceName != MathMlNamespace ||
                child.Name.LocalName is not ("annotation" or "annotation-xml"))
            {
                AddIssue(
                    severity,
                    $"MathML element 'math:semantics' trailing child '{child.Name.LocalName}' must be 'annotation' or 'annotation-xml'.",
                    packagePath,
                    xPath,
                    profileId,
                    issues);
                return;
            }
        }
    }

    private static void ValidatePiecewise(
        List<XElement> children,
        string xPath,
        string? packagePath,
        string profileId,
        OdfIssueSeverity severity,
        List<OdfValidationIssue> issues)
    {
        bool seenOtherwise = false;
        foreach (XElement child in children)
        {
            if (child.Name.NamespaceName != MathMlNamespace ||
                child.Name.LocalName is not ("piece" or "otherwise"))
            {
                AddIssue(
                    severity,
                    $"MathML element 'math:piecewise' can only contain 'piece' or 'otherwise' children, found '{child.Name.LocalName}'.",
                    packagePath,
                    xPath,
                    profileId,
                    issues);
                return;
            }

            if (child.Name.LocalName == "otherwise")
            {
                if (seenOtherwise)
                {
                    AddIssue(
                        severity,
                        "MathML element 'math:piecewise' can contain at most one 'otherwise' child.",
                        packagePath,
                        xPath,
                        profileId,
                        issues);
                    return;
                }

                seenOtherwise = true;
            }
            else if (seenOtherwise)
            {
                AddIssue(
                    severity,
                    "MathML element 'math:piecewise' cannot contain 'piece' after 'otherwise'.",
                    packagePath,
                    xPath,
                    profileId,
                    issues);
                return;
            }
        }
    }

    private static void ValidateAttributes(
        XElement element,
        string localName,
        string xPath,
        string? packagePath,
        string profileId,
        OdfIssueSeverity severity,
        List<OdfValidationIssue> issues)
    {
        s_elementAttributes.TryGetValue(localName, out HashSet<string>? specificAttributes);

        foreach (XAttribute attr in element.Attributes())
        {
            if (attr.IsNamespaceDeclaration)
            {
                continue;
            }

            // Per W3C MathML 3.0 §2.1.6, namespaced foreign attributes (such as xml:*, xlink:*) are permitted.
            if (!string.IsNullOrEmpty(attr.Name.NamespaceName))
            {
                continue;
            }

            string attrName = attr.Name.LocalName;
            bool allowed = s_globalAttributes.Contains(attrName) ||
                specificAttributes is not null && specificAttributes.Contains(attrName);
            if (!allowed)
            {
                AddIssue(
                    severity,
                    $"Attribute '{attrName}' is not allowed on MathML element 'math:{localName}'.",
                    packagePath,
                    xPath + "/@" + attrName,
                    profileId,
                    issues);
                continue;
            }

            if (!IsValidAttributeValue(localName, attrName, attr.Value))
            {
                AddIssue(
                    severity,
                    $"Attribute '{attrName}' on MathML element 'math:{localName}' has invalid value '{attr.Value}'.",
                    packagePath,
                    xPath + "/@" + attrName,
                    profileId,
                    issues);
            }
        }
    }

    private static bool IsValidAttributeValue(string elementName, string attrName, string value)
    {
        switch (attrName)
        {
            case "display":
                return value is "block" or "inline";
            case "mode":
                return value is "display" or "inline";
            case "overflow":
                return value is "linebreak" or "scroll" or "elide" or "truncate" or "scale";
            case "dir":
                return value is "ltr" or "rtl";
            case "mathvariant":
                return value is "normal" or "bold" or "italic" or "bold-italic"
                    or "double-struck" or "bold-fraktur" or "script" or "bold-script" or "fraktur"
                    or "sans-serif" or "bold-sans-serif" or "sans-serif-italic" or "sans-serif-bold-italic"
                    or "monospace" or "initial" or "tailed" or "looped" or "stretched";
            case "fontweight":
                return value is "normal" or "bold";
            case "fontstyle":
                return value is "normal" or "italic";
            case "form":
                return value is "prefix" or "infix" or "postfix";
            case "linebreak":
                return value is "auto" or "newline" or "nobreak" or "goodbreak" or "badbreak";
            case "infixlinebreakstyle":
                return value is "before" or "after" or "duplicate";
            case "linebreakstyle":
                return value is "before" or "after" or "duplicate" or "infixlinebreakstyle";
            case "indentalign":
                return IsIndentAlignValue(value, allowInheritKeyword: false);
            case "indentalignfirst":
            case "indentalignlast":
                return IsIndentAlignValue(value, allowInheritKeyword: true);
            case "displaystyle":
            case "fence":
            case "separator":
            case "stretchy":
            case "symmetric":
            case "largeop":
            case "movablelimits":
            case "accent":
            case "accentunder":
            case "bevelled":
            case "equalrows":
            case "equalcolumns":
                return value is "true" or "false";
            case "alignmentscope":
                return IsListOfTokens(value, static token => token is "true" or "false");
            case "numalign":
            case "denomalign":
            case "stackalign":
                return value is "left" or "center" or "right";
            case "charalign":
                return value is "left" or "center" or "right";
            case "linethickness":
            case "mslinethickness":
                return value is "thin" or "medium" or "thick" || IsMathLength(value);
            case "scriptlevel":
                return s_scriptLevelRegex.IsMatch(value);
            case "rowspan":
            case "columnspan":
            case "selection":
            case "index":
                return s_positiveIntRegex.IsMatch(value);
            case "position":
            case "shift":
            case "length":
                return s_scriptLevelRegex.IsMatch(value);
            case "nargs":
                return value == "nary" || s_positiveIntRegex.IsMatch(value) || value == "0";
            case "mathcolor":
            case "mathbackground":
            case "color":
            case "background":
                return s_hexColorRegex.IsMatch(value) || s_namedColors.Contains(value);
            case "side":
                return value is "left" or "right" or "leftoverlap" or "rightoverlap";
            case "edge":
                return value is "left" or "right";
            case "encoding":
                return !string.IsNullOrWhiteSpace(value);
            case "base":
                return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int rad) && rad >= 2 && rad <= 36;
            case "closure":
                return value is "closed" or "open" or "open-closed" or "closed-open";
            case "order":
                return value is "numeric" or "lexicographic";
            case "occurrence":
                return value is "prefix" or "infix" or "function-model";
            case "scope":
                return value is "local" or "global" or "all";
            case "location":
                return value is "w" or "nw" or "n" or "ne" or "e" or "se" or "s" or "sw";
            case "longdivstyle":
                return value is "lefttop" or "stackedrightright" or "mediumstackedrightright"
                    or "shortstackedrightright" or "righttop" or "left/\\right"
                    or "left)(right" or ":right=right" or "stackedleftleft" or "stackedleftlinetop";
            case "frame":
                return value is "none" or "solid" or "dashed";
            case "rowlines":
            case "columnlines":
                return IsListOfTokens(value, static token => token is "none" or "solid" or "dashed");
            case "rowalign":
                return IsListOfTokens(value, static token => token is "top" or "bottom" or "center" or "baseline" or "axis");
            case "columnalign":
                return IsListOfTokens(value, static token => token is "left" or "center" or "right");
            case "width":
                return elementName == "mpadded"
                    ? s_mpaddedLengthRegex.IsMatch(value)
                    : value == "auto" || IsMathLength(value);
            case "height":
            case "depth":
            case "voffset":
                return elementName == "mpadded"
                    ? s_mpaddedLengthRegex.IsMatch(value)
                    : IsMathLength(value);
            case "lspace":
            case "rspace":
            case "maxsize":
            case "minsize":
            case "mathsize":
            case "fontsize":
            case "scriptminsize":
            case "minlabelspacing":
            case "subscriptshift":
            case "superscriptshift":
            case "maxwidth":
            case "altimg-width":
            case "altimg-height":
            case "altimg-valign":
            case "lineleading":
            case "indentshift":
            case "indentshiftfirst":
            case "indentshiftlast":
            case "leftoverhang":
            case "rightoverhang":
            case "veryverythinmathspace":
            case "verythinmathspace":
            case "thinmathspace":
            case "mediummathspace":
            case "thickmathspace":
            case "verythickmathspace":
            case "veryverythickmathspace":
                return value is "infinity" or "auto" or "small" or "normal" or "big" or "indentshift" or "middle"
                    || IsMathLength(value);
            case "columnwidth":
                return IsListOfTokens(value, static token => token is "auto" or "fit" || IsMathLength(token));
            case "rowspacing":
            case "columnspacing":
            case "framespacing":
                return IsListOfTokens(value, IsMathLength);
            case "scriptsizemultiplier":
                return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal multiplier) && multiplier > 0m;
            default:
                return true;
        }
    }

    private static bool IsIndentAlignValue(string value, bool allowInheritKeyword) =>
        value is "left" or "center" or "right" or "auto" or "id" ||
        allowInheritKeyword && value == "indentalign";

    private static bool IsMathLength(string value) =>
        s_namedSpaces.Contains(value) || s_lengthRegex.IsMatch(value);

    private static bool IsListOfTokens(string value, Func<string, bool> predicate)
    {
        string[] tokens = value.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return false;
        }

        foreach (string token in tokens)
        {
            if (!predicate(token))
            {
                return false;
            }
        }

        return true;
    }

    private static string FormatElementStep(XElement element) =>
        element.Name.NamespaceName == MathMlNamespace
            ? "math:" + element.Name.LocalName
            : element.Name.LocalName;

    private static void AddIssue(
        OdfIssueSeverity severity,
        string message,
        string? packagePath,
        string xPath,
        string profileId,
        List<OdfValidationIssue> issues)
    {
        issues.Add(new OdfValidationIssue(
            severity,
            MathMlRuleId,
            message,
            packagePath,
            xPath,
            profileId: profileId));
    }

    private static HashSet<string> BuildKnownElements()
    {
        var all = new HashSet<string>(s_emptyElements, StringComparer.Ordinal);
        all.UnionWith(s_presentationTokenElements);
        all.UnionWith(s_textAllowedElements);
        all.UnionWith(s_exactArityElements.Keys);
        all.UnionWith(s_generalContainerElements);
        all.UnionWith(s_minOneChildElements);
        all.UnionWith(["mmultiscripts", "mtable", "mtr", "mlabeledtr", "semantics", "piecewise", "matrix", "declare", "mlongdiv"]);
        return all;
    }

    private static HashSet<string> BuildMstyleAttributes()
    {
        var set = new HashSet<string>(s_mathRootAttributes, StringComparer.Ordinal);
        set.UnionWith(s_tokenStyleAttributes);
        set.UnionWith(s_operatorAttributes);
        set.UnionWith(
        [
            "lquote", "rquote",
            "linethickness", "numalign", "denomalign", "bevelled",
            "open", "close", "separators",
            "subscriptshift", "superscriptshift",
            "align", "rowalign", "columnalign", "groupalign", "alignmentscope",
            "columnwidth", "rowspacing", "columnspacing", "rowlines", "columnlines",
            "frame", "framespacing", "equalrows", "equalcolumns", "side", "minlabelspacing",
            "rowspan", "columnspan", "edge",
            "notation", "actiontype", "selection",
            "width", "height", "depth", "voffset",
            "stackalign", "charalign", "charspacing", "leftoverhang", "rightoverhang",
            "mslinethickness", "longdivstyle", "position", "shift", "location", "crossout"
        ]);
        return set;
    }

    private static Dictionary<string, HashSet<string>> BuildElementAttributes()
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        void Register(string name, params string[] extras)
        {
            if (!map.TryGetValue(name, out HashSet<string>? set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                map[name] = set;
            }

            foreach (string extra in extras)
            {
                set.Add(extra);
            }
        }

        // math root & mstyle accept general inheritable presentation styling
        map["math"] = new HashSet<string>(s_mstyleAttributes, StringComparer.Ordinal);
        map["mstyle"] = new HashSet<string>(s_mstyleAttributes, StringComparer.Ordinal);

        foreach (string token in s_presentationTokenElements)
        {
            map[token] = new HashSet<string>(s_tokenStyleAttributes, StringComparer.Ordinal);
        }

        map["mo"].UnionWith(s_operatorAttributes);
        Register("ms", "lquote", "rquote");
        Register("mspace", "width", "height", "depth", "linebreak");
        Register("mglyph", "src", "alt", "width", "height", "valign", "mathbackground");
        Register("maligngroup", "groupalign");
        Register("malignmark", "edge");

        Register("mfrac", "linethickness", "numalign", "denomalign", "bevelled");
        Register("mpadded", "width", "height", "depth", "lspace", "voffset");
        Register("mfenced", "open", "close", "separators");
        Register("menclose", "notation");
        Register("msub", "subscriptshift");
        Register("msup", "superscriptshift");
        Register("msubsup", "subscriptshift", "superscriptshift");
        Register("mmultiscripts", "subscriptshift", "superscriptshift");
        Register("munder", "accentunder", "align");
        Register("mover", "accent", "align");
        Register("munderover", "accent", "accentunder", "align");
        Register("mtable", "align", "rowalign", "columnalign", "groupalign", "alignmentscope",
            "columnwidth", "rowspacing", "columnspacing", "rowlines", "columnlines",
            "frame", "framespacing", "equalrows", "equalcolumns", "displaystyle", "side",
            "minlabelspacing", "width");
        Register("mtr", "rowalign", "columnalign", "groupalign");
        Register("mlabeledtr", "rowalign", "columnalign", "groupalign");
        Register("mtd", "rowspan", "columnspan", "rowalign", "columnalign", "groupalign");
        Register("maction", "actiontype", "selection");

        // MathML 3.0 elementary math
        Register("mstack", "align", "stackalign", "charalign", "charspacing");
        Register("mlongdiv", "align", "stackalign", "charalign", "charspacing", "longdivstyle");
        Register("msgroup", "position", "shift");
        Register("msrow", "position");
        Register("mscarries", "position", "location", "crossout", "scriptsizemultiplier");
        Register("mscarry", "location", "crossout");
        Register("msline", "position", "length", "leftoverhang", "rightoverhang", "mslinethickness");

        // Semantics & content MathML
        Register("semantics", "definitionURL", "encoding", "cd");
        Register("annotation", "definitionURL", "encoding", "cd", "src");
        Register("annotation-xml", "definitionURL", "encoding", "cd", "src", "name");
        Register("cn", "type", "base", "definitionURL", "encoding");
        Register("ci", "type", "definitionURL", "encoding");
        Register("csymbol", "type", "definitionURL", "encoding", "cd");
        Register("cs", "definitionURL", "encoding");
        Register("cbytes", "definitionURL", "encoding");
        Register("share", "src");
        Register("interval", "closure");
        Register("set", "type");
        Register("list", "order");
        Register("declare", "type", "scope", "nargs", "occurrence", "definitionURL", "encoding");
        Register("tendsto", "type");

        // Content operator/constant elements commonly accept definitionURL, encoding, cd, type
        foreach (string element in s_knownElements)
        {
            if (!map.ContainsKey(element))
            {
                Register(element, "definitionURL", "encoding", "cd", "type");
            }
        }

        return map;
    }
}
