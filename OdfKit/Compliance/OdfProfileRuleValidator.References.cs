using System.Xml.Linq;
using OdfKit.Core;

namespace OdfKit.Compliance;

internal static partial class OdfProfileRuleValidator
{
    private static readonly char[] s_xmlWhitespaceChars = [' ', '\t', '\r', '\n'];

    private static readonly HashSet<string> s_endsyncKeywordValues = new(StringComparer.Ordinal)
    {
        "first",
        "last",
        "all",
        "media"
    };

    private static readonly (XName AttributeName, string DisplayName)[] s_singleIdRefAttributes =
    [
        (XName.Get("change-id", OdfNamespaces.Text), "text:change-id"),
        (XName.Get("master-element", OdfNamespaces.Presentation), "presentation:master-element"),
        (XName.Get("targetElement", OdfNamespaces.Smil), "smil:targetElement"),
        (XName.Get("caption-id", OdfNamespaces.Draw), "draw:caption-id"),
        (XName.Get("shape-id", OdfNamespaces.Draw), "draw:shape-id"),
        (XName.Get("start-shape", OdfNamespaces.Draw), "draw:start-shape"),
        (XName.Get("end-shape", OdfNamespaces.Draw), "draw:end-shape"),
        (XName.Get("control", OdfNamespaces.Draw), "draw:control"),
        (XName.Get("continue-list", OdfNamespaces.Text), "text:continue-list"),
    ];

    private static readonly XName s_xmlIdName = XName.Get("id", OdfNamespaces.Xml);
    private static readonly XName s_smilEndsyncName = XName.Get("endsync", OdfNamespaces.Smil);
    private static readonly XName s_drawNavOrderName = XName.Get("nav-order", OdfNamespaces.Draw);
    private static readonly XName s_officeVersionName = XName.Get("version", OdfNamespaces.Office);
    private static readonly XName s_styleName = XName.Get("name", OdfNamespaces.Style);
    private static readonly XName s_styleFamily = XName.Get("family", OdfNamespaces.Style);
    private static readonly XName s_tableName = XName.Get("name", OdfNamespaces.Table);

    private static void ValidateReferences(
        XElement root,
        string? packagePath,
        OdfComplianceProfile profile,
        OdfSchemaSet schema,
        OdfPolicyRule rule,
        List<OdfValidationIssue> issues)
    {
        ValidateIdReferences(root, packagePath, profile, schema.Version, rule, issues);
        ValidateUniqueStyleNames(root, packagePath, profile, rule, issues);
        ValidateUniqueNamedExpressions(root, packagePath, profile, rule, issues);
    }

    private static void ValidateIdReferences(
        XElement root,
        string? packagePath,
        OdfComplianceProfile profile,
        OdfVersion documentVersion,
        OdfPolicyRule rule,
        List<OdfValidationIssue> issues)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (XElement element in root.DescendantsAndSelf())
        {
            string? id = TrimXmlWhitespace((string?)element.Attribute(s_xmlIdName));
            if (id is not null && id.Length > 0)
            {
                ids.Add(id);
            }
        }

        foreach (XElement element in root.DescendantsAndSelf())
        {
            OdfVersion effectiveVersion = ResolveEffectiveElementVersion(element, root, documentVersion);
            if (effectiveVersion is not (OdfVersion.Odf12 or OdfVersion.Odf13 or OdfVersion.Odf14))
            {
                continue;
            }

            foreach ((XName attributeName, string displayName) in s_singleIdRefAttributes)
            {
                string? target = TrimXmlWhitespace((string?)element.Attribute(attributeName));
                if (target is not null && target.Length > 0 && !ids.Contains(target))
                {
                    issues.Add(new OdfValidationIssue(
                        rule.DefaultSeverity,
                        "ODF3144",
                        $"The {displayName} attribute references missing xml:id '{target}'.",
                        packagePath,
                        $"/{root.Name.LocalName}//{element.Name.LocalName}/@{displayName}",
                        profileId: profile.Id));
                }
            }

            string? endsync = TrimXmlWhitespace((string?)element.Attribute(s_smilEndsyncName));
            if (endsync is not null && endsync.Length > 0 && !s_endsyncKeywordValues.Contains(endsync) && !ids.Contains(endsync))
            {
                issues.Add(new OdfValidationIssue(
                    rule.DefaultSeverity,
                    "ODF3144",
                    $"The smil:endsync attribute references missing xml:id '{endsync}'.",
                    packagePath,
                    $"/{root.Name.LocalName}//{element.Name.LocalName}/@smil:endsync",
                    profileId: profile.Id));
            }

            string? navOrder = (string?)element.Attribute(s_drawNavOrderName);
            if (navOrder is not null)
            {
                foreach (string token in navOrder.Split(s_xmlWhitespaceChars, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!ids.Contains(token))
                    {
                        issues.Add(new OdfValidationIssue(
                            rule.DefaultSeverity,
                            "ODF3144",
                            $"The draw:nav-order attribute references missing xml:id '{token}'.",
                            packagePath,
                            $"/{root.Name.LocalName}//{element.Name.LocalName}/@draw:nav-order",
                            profileId: profile.Id));
                    }
                }
            }
        }
    }

    private static void ValidateUniqueStyleNames(
        XElement root,
        string? packagePath,
        OdfComplianceProfile profile,
        OdfPolicyRule rule,
        List<OdfValidationIssue> issues)
    {
        foreach (XElement container in root.DescendantsAndSelf())
        {
            if (container.Name.NamespaceName != OdfNamespaces.Office ||
                container.Name.LocalName is not ("styles" or "automatic-styles"))
            {
                continue;
            }

            HashSet<(string Name, string Family)> seen = new();
            foreach (XElement child in container.Elements())
            {
                if (child.Name.NamespaceName != OdfNamespaces.Style || child.Name.LocalName != "style")
                {
                    continue;
                }

                string? name = TrimXmlWhitespace((string?)child.Attribute(s_styleName));
                string? family = TrimXmlWhitespace((string?)child.Attribute(s_styleFamily));
                if (name is null || name.Length == 0 || family is null || family.Length == 0)
                {
                    continue;
                }

                if (!seen.Add((name, family)))
                {
                    // LibreOffice Impress／Draw 產生的部分 OASIS ODF 1.3 官方測試檔會在
                    // office:styles 中重複寫入相同的 style:style（如 A4／graphic），且 TDF ODF
                    // Validator 與 OPF 皆接受，故比照 ODF3131 以警告回報而非阻擋。
                    issues.Add(new OdfValidationIssue(
                        OdfIssueSeverity.Warning,
                        "ODF3145",
                        $"Duplicate style:style definition for style:name '{name}' and style:family '{family}' in office:{container.Name.LocalName}.",
                        packagePath,
                        $"/{root.Name.LocalName}//office:{container.Name.LocalName}/style:style",
                        profileId: profile.Id));
                }
            }
        }
    }

    private static void ValidateUniqueNamedExpressions(
        XElement root,
        string? packagePath,
        OdfComplianceProfile profile,
        OdfPolicyRule rule,
        List<OdfValidationIssue> issues)
    {
        foreach (XElement container in root.DescendantsAndSelf())
        {
            if (container.Name.NamespaceName != OdfNamespaces.Table ||
                container.Name.LocalName != "named-expressions")
            {
                continue;
            }

            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (XElement child in container.Elements())
            {
                if (child.Name.NamespaceName != OdfNamespaces.Table ||
                    child.Name.LocalName is not ("named-range" or "named-expression"))
                {
                    continue;
                }

                string? name = TrimXmlWhitespace((string?)child.Attribute(s_tableName));
                if (name is not null && name.Length > 0 && !seen.Add(name))
                {
                    issues.Add(new OdfValidationIssue(
                        rule.DefaultSeverity,
                        "ODF3146",
                        $"Duplicate table:{child.Name.LocalName} definition for table:name '{name}' in table:named-expressions.",
                        packagePath,
                        $"/{root.Name.LocalName}//table:named-expressions/table:{child.Name.LocalName}",
                        profileId: profile.Id));
                }
            }
        }
    }

    private static OdfVersion ResolveEffectiveElementVersion(XElement element, XElement root, OdfVersion documentVersion)
    {
        for (XElement? current = element; current is not null && current != root; current = current.Parent)
        {
            if (current.Name.NamespaceName == OdfNamespaces.Office && current.Name.LocalName == "document")
            {
                return OdfVersionInfo.TryParseVersionString((string?)current.Attribute(s_officeVersionName), out OdfVersion declared)
                    ? declared
                    : documentVersion;
            }
        }

        return documentVersion;
    }

    private static string? TrimXmlWhitespace(string? value) =>
        value?.Trim(s_xmlWhitespaceChars);
}
