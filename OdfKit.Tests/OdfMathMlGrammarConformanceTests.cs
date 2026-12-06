using System;
using System.IO;
using System.Linq;
using System.Text;
using OdfKit.Compliance;
using OdfKit.Core;
using Xunit;

namespace OdfKit.Tests;

/// <summary>
/// Verifies MathML 2.0 and 3.0 structural, arity, namespace, and datatype conformance checks across ODF versions.
/// 驗證跨 ODF 版本之 MathML 2.0 與 3.0 結構、元數、命名空間及型別合規檢核。
/// </summary>
[Trait(TestCategories.Kind, TestCategories.Compliance)]
public class OdfMathMlGrammarConformanceTests
{
    private const string MathNs = "http://www.w3.org/1998/Math/MathML";

    /// <summary>
    /// Verifies that valid bare MathML presentation, table, script, annotation, and content structures pass without warnings or errors.
    /// 驗證合法的裸 MathML 表現式、表格、上下標、標註與內容標記皆可通過驗證且不產生錯誤或 ODF3103 警告。
    /// </summary>
    [Theory]
    [MemberData(nameof(ValidBareMathMlCases))]
    public void ValidBareMathMlDocumentsPassStrictAndExtendedProfiles(string caseName, OdfVersion version, string mathXml)
    {
        OdfValidationReport report = ValidateBareFormula(mathXml, version, strict: version >= OdfVersion.Odf12);
        Assert.True(
            report.IsValid,
            $"{caseName} unexpectedly failed: {string.Join("; ", report.Issues.Select(i => $"{i.RuleId}:{i.Message}"))}");
        Assert.DoesNotContain(report.Issues, issue => issue.RuleId is "ODF3103" or "ODF3151");
    }

    /// <summary>
    /// Verifies that structurally invalid MathML trees, wrong arities, disallowed attributes, and version mismatches are rejected with blocking ODF3151 errors.
    /// 驗證結構錯誤、元數不符、非法屬性與版本不相容的 MathML 會以阻擋性 ODF3151 錯誤拒絕。
    /// </summary>
    [Theory]
    [MemberData(nameof(InvalidMathMlCases))]
    public void InvalidMathMlStructuresAndAttributesAreRejectedWithBlockingErrors(string caseName, OdfVersion version, string mathXml)
    {
        OdfValidationReport report = ValidateBareFormula(mathXml, version, strict: version >= OdfVersion.Odf12);
        Assert.False(report.IsValid, $"{caseName} should have failed validation.");
        Assert.Contains(
            report.Issues,
            issue => issue.RuleId == "ODF3151" && issue.Severity is OdfIssueSeverity.Error or OdfIssueSeverity.Fatal);
    }

    /// <summary>
    /// Verifies that MathML fragments embedded inside ODF draw:object and legacy office:formula envelopes are validated.
    /// 驗證嵌入於 ODF draw:object 與相容 office:formula 外殼內的 MathML 片段亦受規則檢查。
    /// </summary>
    [Fact]
    public void EmbeddedMathMlInsideTextObjectAndFormulaEnvelopeIsValidated()
    {
        string validDoc =
            $"<office:document-content xmlns:office='{OdfNamespaces.Office}' xmlns:text='{OdfNamespaces.Text}' xmlns:draw='{OdfNamespaces.Draw}' xmlns:svg='{OdfNamespaces.Svg}' xmlns:math='{MathNs}' office:version='1.4'>" +
            "<office:body><office:text><text:p><draw:frame svg:width='20mm' svg:height='10mm'>" +
            "<draw:object><math:math display='inline'><math:mfrac><math:mi>a</math:mi><math:mn>2</math:mn></math:mfrac></math:math></draw:object>" +
            "</draw:frame></text:p></office:text></office:body></office:document-content>";
        OdfValidationReport validReport = ValidatePackageContent(OdfDocumentKind.Text, OdfVersion.Odf14, validDoc);
        Assert.True(validReport.IsValid, string.Join("; ", validReport.Issues.Select(i => $"{i.RuleId}:{i.Message}")));
        Assert.DoesNotContain(validReport.Issues, issue => issue.RuleId == "ODF3151");

        string invalidDoc = validDoc.Replace("<math:mn>2</math:mn>", string.Empty, StringComparison.Ordinal);
        OdfValidationReport invalidReport = ValidatePackageContent(OdfDocumentKind.Text, OdfVersion.Odf14, invalidDoc);
        Assert.False(invalidReport.IsValid);
        Assert.Contains(invalidReport.Issues, issue => issue.RuleId == "ODF3151");

        string invalidFormulaProxy =
            $"<office:document-content xmlns:office='{OdfNamespaces.Office}' xmlns:math='{MathNs}' office:version='1.4'>" +
            "<office:body><office:formula><math:math><math:mfrac><math:mi>x</math:mi></math:mfrac></math:math></office:formula></office:body></office:document-content>";
        OdfValidationReport proxyReport = ValidatePackageContent(OdfDocumentKind.Formula, OdfVersion.Odf14, invalidFormulaProxy);
        Assert.False(proxyReport.IsValid);
        Assert.Contains(proxyReport.Issues, issue => issue.RuleId == "ODF3151");
        Assert.Contains(proxyReport.Issues, issue => issue.RuleId == "ODF3103");
    }

    public static TheoryData<string, OdfVersion, string> ValidBareMathMlCases() =>
        new()
        {
            {
                "LibreOfficeSemanticsWithStarMath",
                OdfVersion.Odf13,
                $"<math xmlns='{MathNs}' display='block'><semantics><mrow><msup><mi mathvariant='italic'>x</mi><mn>2</mn></msup><mo>+</mo><mn>1</mn></mrow><annotation encoding='StarMath 5.0'>x^2 + 1</annotation></semantics></math>"
            },
            {
                "PresentationScriptsAndMmultiscripts",
                OdfVersion.Odf12,
                $"<math xmlns='{MathNs}'><mrow><mfrac linethickness='thin'><msqrt><mi>a</mi></msqrt><mroot><mi>b</mi><mn>3</mn></mroot></mfrac><msubsup><mo>∫</mo><mn>0</mn><mn>1</mn></msubsup><mmultiscripts><mi>X</mi><mn>1</mn><none/><mprescripts/><mi>a</mi><mi>b</mi></mmultiscripts></mrow></math>"
            },
            {
                "PresentationMatrixAndMlabeledtr",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mtable frame='solid' rowlines='none dashed'><mlabeledtr><mtd><mtext>(1)</mtext></mtd><mtd><mi>x</mi></mtd><mtd><mn>0</mn></mtd></mlabeledtr><mtr><mtd><mi>y</mi></mtd><mtd><mn>1</mn></mtd></mtr></mtable></math>"
            },
            {
                "AnnotationXmlForeignSvgAndNestedMathMl",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><semantics><mi>x</mi><annotation-xml encoding='SVG1.1'><svg xmlns='http://www.w3.org/2000/svg'><rect width='10' height='10'/></svg></annotation-xml><annotation-xml encoding='MathML-Content'><apply><plus/><cn base='16'>FF</cn><ci>x</ci></apply></annotation-xml></semantics></math>"
            },
            {
                "ContentMathMlPiecewiseAndMatrix",
                OdfVersion.Odf13,
                $"<math xmlns='{MathNs}'><mrow><piecewise><piece><cn type='real'>1<sep/>0</cn><apply><gt/><ci>x</ci><cn>0</cn></apply></piece><otherwise><cn>0</cn></otherwise></piecewise><matrix><matrixrow><cn>1</cn><cn>0</cn></matrixrow></matrix><interval closure='closed-open'><cn>0</cn><infinity/></interval></mrow></math>"
            },
            {
                "MathMl3ElementaryMathInOdf14",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mstack stackalign='right'><msrow><mn>123</mn></msrow><msrow><mo>+</mo><mn>45</mn></msrow><msline/><msrow><mn>168</mn></msrow></mstack></math>"
            },
            {
                "Odf10AndMpaddedUnits",
                OdfVersion.Odf10,
                $"<math xmlns='{MathNs}' mode='display'><mstyle mathvariant='bold' mathcolor='#112233' scriptlevel='+1' displaystyle='true'><mpadded width='+1em' height='2 height'><mi>z</mi><mspace width='thinmathspace'/></mpadded></mstyle></math>"
            }
        };

    public static TheoryData<string, OdfVersion, string> InvalidMathMlCases() =>
        new()
        {
            {
                "UnknownMathMlElement",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mbogus><mi>x</mi></mbogus></math>"
            },
            {
                "ForeignElementOutsideAnnotationXml",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}' xmlns:svg='http://www.w3.org/2000/svg'><mrow><svg:rect/></mrow></math>"
            },
            {
                "LayoutElementInsideToken",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mi><mfrac><mi>a</mi><mi>b</mi></mfrac></mi></math>"
            },
            {
                "NonEmptyMspace",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mspace width='1em'><mi>bad</mi></mspace></math>"
            },
            {
                "NonEmptyContentOperator",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><apply><plus><ci>x</ci></plus><ci>y</ci></apply></math>"
            },
            {
                "RawTextDirectlyInsideMrow",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mrow>raw text</mrow></math>"
            },
            {
                "MfracWrongArity",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mfrac><mi>x</mi></mfrac></math>"
            },
            {
                "MrootWrongArity",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mroot><mi>x</mi><mn>2</mn><mn>3</mn></mroot></math>"
            },
            {
                "MsubsupWrongArity",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><msubsup><mi>x</mi><mn>0</mn></msubsup></math>"
            },
            {
                "MmultiscriptsOddPostScripts",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mmultiscripts><mi>X</mi><mn>1</mn></mmultiscripts></math>"
            },
            {
                "MmultiscriptsStartsWithMprescripts",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mmultiscripts><mprescripts/><mn>1</mn><mn>2</mn></mmultiscripts></math>"
            },
            {
                "MmultiscriptsDuplicateMprescripts",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mmultiscripts><mi>X</mi><mprescripts/><mn>1</mn><mn>2</mn><mprescripts/><mn>3</mn><mn>4</mn></mmultiscripts></math>"
            },
            {
                "MtableDirectMtdWithoutMtr",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mtable><mtd><mi>x</mi></mtd></mtable></math>"
            },
            {
                "MlabeledtrWithoutChildren",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mtable><mlabeledtr/></mtable></math>"
            },
            {
                "SemanticsBeginsWithAnnotation",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><semantics><annotation encoding='text'>a</annotation><mi>a</mi></semantics></math>"
            },
            {
                "SemanticsTrailingNonAnnotationChild",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><semantics><mi>a</mi><mi>b</mi></semantics></math>"
            },
            {
                "AnnotationWithChildElement",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><semantics><mi>a</mi><annotation encoding='text'><mi>b</mi></annotation></semantics></math>"
            },
            {
                "PiecewisePieceAfterOtherwise",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><piecewise><otherwise><cn>0</cn></otherwise><piece><cn>1</cn><true/></piece></piecewise></math>"
            },
            {
                "NoneOutsideMmultiscripts",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mrow><none/></mrow></math>"
            },
            {
                "MathMl3MstackRejectedInOdf13",
                OdfVersion.Odf13,
                $"<math xmlns='{MathNs}'><mstack><msrow><mn>1</mn></msrow></mstack></math>"
            },
            {
                "UnknownUnprefixedAttribute",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mi bogus='1'>x</mi></math>"
            },
            {
                "ElementSpecificAttributeOnWrongElement",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mi linethickness='thin'>x</mi></math>"
            },
            {
                "InvalidDisplayValue",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}' display='floating'><mi>x</mi></math>"
            },
            {
                "InvalidMathvariantValue",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mi mathvariant='cursive'>x</mi></math>"
            },
            {
                "InvalidBooleanStretchyValue",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mo stretchy='yes'>(</mo></math>"
            },
            {
                "InvalidLinethicknessValue",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mfrac linethickness='huge'><mi>a</mi><mi>b</mi></mfrac></math>"
            },
            {
                "InvalidRowspanZero",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mtable><mtr><mtd rowspan='0'><mi>a</mi></mtd></mtr></mtable></math>"
            },
            {
                "InvalidColorHex",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><mi mathcolor='#12'>x</mi></math>"
            },
            {
                "InvalidCnBaseRange",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><cn base='37'>10</cn></math>"
            },
            {
                "InvalidMathMlInsideAnnotationXml",
                OdfVersion.Odf14,
                $"<math xmlns='{MathNs}'><semantics><mi>x</mi><annotation-xml encoding='MathML-Presentation'><math xmlns='{MathNs}'><mfrac><mi>x</mi></mfrac></math></annotation-xml></semantics></math>"
            }
        };

    private static OdfValidationReport ValidateBareFormula(string contentXml, OdfVersion version, bool strict)
    {
        using var stream = new MemoryStream();
        using (OdfPackage writer = OdfDocumentFactory.CreatePackage(stream, OdfDocumentKind.Formula, version, leaveOpen: true))
        {
            writer.WriteEntry("content.xml", Encoding.UTF8.GetBytes(contentXml), "text/xml");
            writer.Save();
        }

        stream.Position = 0;
        using OdfPackage package = OdfPackage.Open(stream);
        OdfComplianceProfile profile = ResolveProfile(version, strict);
        return OdfPackageValidator.Validate(package, profile);
    }

    private static OdfValidationReport ValidatePackageContent(OdfDocumentKind kind, OdfVersion version, string contentXml)
    {
        using var stream = new MemoryStream();
        using (OdfPackage writer = OdfDocumentFactory.CreatePackage(stream, kind, version, leaveOpen: true))
        {
            writer.WriteEntry("content.xml", Encoding.UTF8.GetBytes(contentXml), "text/xml");
            writer.Save();
        }

        stream.Position = 0;
        using OdfPackage package = OdfPackage.Open(stream);
        return OdfPackageValidator.Validate(package, ResolveProfile(version, strict: true));
    }

    private static OdfComplianceProfile ResolveProfile(OdfVersion version, bool strict) =>
        version switch
        {
            OdfVersion.Odf10 => OdfComplianceProfiles.OasisOdf10,
            OdfVersion.Odf11 => OdfComplianceProfiles.OasisOdf11,
            OdfVersion.Odf12 => strict ? OdfComplianceProfiles.OasisOdf12Strict : OdfComplianceProfiles.OasisOdf12Extended,
            OdfVersion.Odf13 => strict ? OdfComplianceProfiles.OasisOdf13Strict : OdfComplianceProfiles.OasisOdf13Extended,
            _ => strict ? OdfComplianceProfiles.OasisOdf14Strict : OdfComplianceProfiles.OasisOdf14Extended
        };
}
