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

    private sealed class PackageReferences
    {
        private sealed class PackageScope
        {
            internal readonly HashSet<string> MasterPages = new(StringComparer.Ordinal);
            internal readonly HashSet<string> FontFaces = new(StringComparer.Ordinal);
            internal readonly HashSet<string> CommonStyles = new(StringComparer.Ordinal);
        }

        private sealed class StreamScope
        {
            internal readonly HashSet<string> PageLayouts = new(StringComparer.Ordinal);
            internal readonly HashSet<string> AutomaticStyles = new(StringComparer.Ordinal);
        }

        private static readonly XName s_officeMasterStyles = XName.Get("master-styles", OdfNamespaces.Office);
        private static readonly XName s_officeFontFaceDecls = XName.Get("font-face-decls", OdfNamespaces.Office);
        private static readonly XName s_officeStyles = XName.Get("styles", OdfNamespaces.Office);
        private static readonly XName s_officeAutomaticStyles = XName.Get("automatic-styles", OdfNamespaces.Office);
        private static readonly XName s_styleMasterPage = XName.Get("master-page", OdfNamespaces.Style);
        private static readonly XName s_stylePageLayout = XName.Get("page-layout", OdfNamespaces.Style);
        private static readonly XName s_styleFontFace = XName.Get("font-face", OdfNamespaces.Style);
        private static readonly XName s_styleTextProperties = XName.Get("text-properties", OdfNamespaces.Style);
        private static readonly XName s_presentationNotes = XName.Get("notes", OdfNamespaces.Presentation);
        private static readonly XName s_drawPage = XName.Get("page", OdfNamespaces.Draw);

        private static readonly (XName Element, XName Attribute, string Display)[] s_masterPageRefAttrs =
        [
            (XName.Get("style", OdfNamespaces.Style), XName.Get("master-page-name", OdfNamespaces.Style), "style:master-page-name"),
            (s_drawPage, XName.Get("master-page-name", OdfNamespaces.Draw), "draw:master-page-name"),
            (s_styleMasterPage, XName.Get("next-style-name", OdfNamespaces.Style), "style:next-style-name"),
        ];

        private static readonly (XName Element, XName Attribute, string Display)[] s_pageLayoutRefAttrs =
        [
            (s_styleMasterPage, XName.Get("page-layout-name", OdfNamespaces.Style), "style:page-layout-name"),
            (s_presentationNotes, XName.Get("page-layout-name", OdfNamespaces.Style), "style:page-layout-name"),
        ];

        private static readonly (XName Attribute, string Display)[] s_fontNameAttrs =
        [
            (XName.Get("font-name", OdfNamespaces.Style), "style:font-name"),
            (XName.Get("font-name-asian", OdfNamespaces.Style), "style:font-name-asian"),
            (XName.Get("font-name-complex", OdfNamespaces.Style), "style:font-name-complex"),
        ];

        private static readonly (XName Attribute, string Display)[] s_styleRefAttrs =
        [
            (XName.Get("parent-style-name", OdfNamespaces.Style), "style:parent-style-name"),
            (XName.Get("next-style-name", OdfNamespaces.Style), "style:next-style-name"),
            (XName.Get("data-style-name", OdfNamespaces.Style), "style:data-style-name"),
            (XName.Get("percentage-data-style-name", OdfNamespaces.Style), "style:percentage-data-style-name"),
            (XName.Get("list-style-name", OdfNamespaces.Style), "style:list-style-name"),
            (XName.Get("style-name", OdfNamespaces.Text), "text:style-name"),
            (XName.Get("style-name", OdfNamespaces.Table), "table:style-name"),
            (XName.Get("default-cell-style-name", OdfNamespaces.Table), "table:default-cell-style-name"),
            (XName.Get("style-name", OdfNamespaces.Draw), "draw:style-name"),
            (XName.Get("text-style-name", OdfNamespaces.Draw), "draw:text-style-name"),
            (XName.Get("style-name", OdfNamespaces.Presentation), "presentation:style-name"),
            (XName.Get("style-name", OdfNamespaces.Chart), "chart:style-name"),
        ];

        private readonly Dictionary<string, PackageScope> _packageScopes = new(StringComparer.Ordinal);
        private readonly List<(OdfIssueSeverity? SeverityOverride, string RuleId, string Message, string? Path, string XPath, Func<bool> IsResolved)> _checks = [];

        internal void Collect(XElement root, string? packagePath, OdfVersion version)
        {
            string normalizedPath = (packagePath ?? string.Empty).Replace('\\', '/');
            int separator = normalizedPath.LastIndexOf('/');
            string scopeKey = separator < 0 ? string.Empty : normalizedPath.Substring(0, separator + 1);
            if (!_packageScopes.TryGetValue(scopeKey, out PackageScope? rootPackageScope))
            {
                rootPackageScope = new PackageScope();
                _packageScopes.Add(scopeKey, rootPackageScope);
            }

            StreamScope rootStreamScope = new();
            Dictionary<XElement, (PackageScope Package, StreamScope Stream)> inlineScopes = [];

            foreach (XElement element in root.DescendantsAndSelf())
            {
                (PackageScope pkgScope, StreamScope streamScope, OdfVersion effectiveVersion) =
                    ResolveScopes(element, root, version, rootPackageScope, rootStreamScope, inlineScopes);

                CollectDefinitions(element, pkgScope, streamScope);

                if (effectiveVersion is not (OdfVersion.Odf12 or OdfVersion.Odf13 or OdfVersion.Odf14))
                {
                    continue;
                }

                CollectReferenceChecks(element, root, packagePath, pkgScope, streamScope);
            }
        }

        internal void Validate(OdfComplianceProfile profile, OdfPolicyRule rule, List<OdfValidationIssue> issues)
        {
            foreach (var check in _checks)
            {
                if (!check.IsResolved())
                {
                    issues.Add(new OdfValidationIssue(
                        check.SeverityOverride ?? rule.DefaultSeverity,
                        check.RuleId,
                        check.Message,
                        check.Path,
                        check.XPath,
                        profileId: profile.Id));
                }
            }
        }

        private static (PackageScope Package, StreamScope Stream, OdfVersion Version) ResolveScopes(
            XElement element,
            XElement root,
            OdfVersion documentVersion,
            PackageScope rootPackageScope,
            StreamScope rootStreamScope,
            Dictionary<XElement, (PackageScope Package, StreamScope Stream)> inlineScopes)
        {
            for (XElement? current = element; current is not null && current != root; current = current.Parent)
            {
                if (current.Name.NamespaceName == OdfNamespaces.Office && current.Name.LocalName == "document")
                {
                    if (!inlineScopes.TryGetValue(current, out var inline))
                    {
                        inline = (new PackageScope(), new StreamScope());
                        inlineScopes.Add(current, inline);
                    }

                    OdfVersion declared = OdfVersionInfo.TryParseVersionString((string?)current.Attribute(s_officeVersionName), out OdfVersion parsed)
                        ? parsed
                        : documentVersion;
                    return (inline.Package, inline.Stream, declared);
                }
            }

            return (rootPackageScope, rootStreamScope, documentVersion);
        }

        private static void CollectDefinitions(XElement element, PackageScope pkgScope, StreamScope streamScope)
        {
            if (element.Name == s_styleMasterPage && element.Parent?.Name == s_officeMasterStyles)
            {
                string? name = TrimXmlWhitespace((string?)element.Attribute(s_styleName));
                if (name is not null && name.Length > 0)
                {
                    pkgScope.MasterPages.Add(name);
                }
                return;
            }

            if (element.Name == s_stylePageLayout && element.Parent?.Name == s_officeAutomaticStyles)
            {
                string? name = TrimXmlWhitespace((string?)element.Attribute(s_styleName));
                if (name is not null && name.Length > 0)
                {
                    streamScope.PageLayouts.Add(name);
                }
                return;
            }

            if (element.Name == s_styleFontFace && element.Parent?.Name == s_officeFontFaceDecls)
            {
                string? name = TrimXmlWhitespace((string?)element.Attribute(s_styleName));
                if (name is not null && name.Length > 0)
                {
                    pkgScope.FontFaces.Add(name);
                }
                return;
            }

            if (IsStyleDeclarationElement(element) && element.Parent is { } parent)
            {
                string? name = TrimXmlWhitespace((string?)element.Attribute(s_styleName));
                if (name is null || name.Length == 0)
                {
                    return;
                }

                if (parent.Name == s_officeStyles)
                {
                    pkgScope.CommonStyles.Add(name);
                }
                else if (parent.Name == s_officeAutomaticStyles)
                {
                    streamScope.AutomaticStyles.Add(name);
                }
            }
        }

        private static bool IsStyleDeclarationElement(XElement element)
        {
            string ns = element.Name.NamespaceName;
            string local = element.Name.LocalName;
            if (ns == OdfNamespaces.Style)
            {
                return local == "style";
            }

            if (ns == OdfNamespaces.Text)
            {
                return local is "list-style" or "outline-style";
            }

            if (ns == OdfNamespaces.Number)
            {
                return local is "number-style" or "currency-style" or "percentage-style"
                    or "date-style" or "time-style" or "boolean-style" or "text-style";
            }

            return false;
        }

        private void CollectReferenceChecks(
            XElement element,
            XElement root,
            string? packagePath,
            PackageScope pkgScope,
            StreamScope streamScope)
        {
            foreach ((XName elemName, XName attrName, string display) in s_masterPageRefAttrs)
            {
                if (element.Name != elemName)
                {
                    continue;
                }

                string? target = TrimXmlWhitespace((string?)element.Attribute(attrName));
                if (target is not null && target.Length > 0)
                {
                    _checks.Add((
                        null,
                        "ODF3147",
                        $"The {display} attribute references missing master-page '{target}'.",
                        packagePath,
                        $"/{root.Name.LocalName}//{element.Name.LocalName}/@{display}",
                        () => pkgScope.MasterPages.Contains(target)));
                }
            }

            foreach ((XName elemName, XName attrName, string display) in s_pageLayoutRefAttrs)
            {
                if (element.Name != elemName)
                {
                    continue;
                }

                string? target = TrimXmlWhitespace((string?)element.Attribute(attrName));
                if (target is not null && target.Length > 0)
                {
                    _checks.Add((
                        null,
                        "ODF3148",
                        $"The {display} attribute references missing page-layout '{target}'.",
                        packagePath,
                        $"/{root.Name.LocalName}//{element.Name.LocalName}/@{display}",
                        () => streamScope.PageLayouts.Contains(target)));
                }
            }

            if (element.Name == s_styleTextProperties)
            {
                foreach ((XName attrName, string display) in s_fontNameAttrs)
                {
                    string? target = TrimXmlWhitespace((string?)element.Attribute(attrName));
                    if (target is not null && target.Length > 0)
                    {
                        _checks.Add((
                            null,
                            "ODF3149",
                            $"The {display} attribute references missing style:font-face '{target}'.",
                            packagePath,
                            $"/{root.Name.LocalName}//style:text-properties/@{display}",
                            () => pkgScope.FontFaces.Contains(target)));
                    }
                }
            }

            foreach ((XName attrName, string display) in s_styleRefAttrs)
            {
                if (element.Name == s_styleMasterPage && display == "style:next-style-name")
                {
                    // style:master-page 上的 style:next-style-name 參照的是另一主版頁面（ODF3147），非 style:style。
                    continue;
                }

                // LibreOffice Calc／Writer 產生的 OASIS ODF 1.3 官方測試檔會在頁首頁尾或未使用目錄樣板中
                // 參照內建隱含樣式（如 N2、Contents_20_2～10），且 TDF ODF Validator 接受，故 ODF3150 比照 ODF3131／ODF3145 採 Warning。
                string? target = TrimXmlWhitespace((string?)element.Attribute(attrName));
                if (target is not null && target.Length > 0)
                {
                    _checks.Add((
                        OdfIssueSeverity.Warning,
                        "ODF3150",
                        $"The {display} attribute references missing style '{target}'.",
                        packagePath,
                        $"/{root.Name.LocalName}//{element.Name.LocalName}/@{display}",
                        () => pkgScope.CommonStyles.Contains(target) || streamScope.AutomaticStyles.Contains(target)));
                }
            }
        }
    }
}
