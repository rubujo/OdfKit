using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using OdfKit.Formula;
using OdfKit.Spreadsheet;
using Xunit;

namespace OdfKit.Tests;

/// <summary>
/// Verifies OpenFormula edge-case evaluation semantics across expression precedence,
/// type coercion, error propagation, variance, blank coercion, lookup, and criteria.
/// 驗證 OpenFormula 在運算式優先順序、型別強轉、錯誤傳播、變異數、空白強轉、查表與條件準則等邊界案例的計算語意。
/// </summary>
[Trait(TestCategories.Kind, TestCategories.Compliance)]
public sealed class OpenFormulaEdgeCaseOracleTests
{
    /// <summary>
    /// Verifies scalar expression precedence, type conversion, error propagation,
    /// variance, and core function edge-case semantics against OpenFormula rules.
    /// 依據 OpenFormula 規範驗證純量運算式優先順序、型別轉換、錯誤傳播、變異數與核心函式邊界語意。
    /// </summary>
    /// <param name="category">The semantic category under test. / 受測語意分類。</param>
    /// <param name="formula">The OpenFormula expression string. / OpenFormula 運算式字串。</param>
    /// <param name="expectedType">The expected CLR kind (<c>number</c>, <c>bool</c>, <c>string</c>, <c>error</c>). / 預期結果型別標記。</param>
    /// <param name="expectedValue">The expected scalar representation. / 預期純量表示值。</param>
    [Theory]
    [InlineData("precedence", "of:=-2^2", "number", "4")]
    [InlineData("precedence", "of:=-(2^2)", "number", "-4")]
    [InlineData("precedence", "of:=1+2*3^2", "number", "19")]
    [InlineData("precedence", "of:=\"1\"&\"2\"&3", "string", "123")]
    [InlineData("comparison", "of:=\"2\"=2", "bool", "False")]
    [InlineData("comparison", "of:=1<>\"1\"", "bool", "True")]
    [InlineData("coercion", "of:=1+TRUE()", "number", "2")]
    [InlineData("coercion", "of:=1+FALSE()", "number", "1")]
    [InlineData("coercion", "of:=\"5\"+3", "number", "8")]
    [InlineData("coercion", "of:=\"abc\"+1", "error", "#VALUE!")]
    [InlineData("coercion", "of:=N(\"abc\")", "number", "0")]
    [InlineData("coercion", "of:=N(TRUE())", "number", "1")]
    [InlineData("coercion", "of:=T(123)", "string", "")]
    [InlineData("coercion", "of:=VALUE(\"12.5\")", "number", "12.5")]
    [InlineData("error", "of:=1/0", "error", "#DIV/0!")]
    [InlineData("error", "of:=IFERROR(1/0;42)", "number", "42")]
    [InlineData("error", "of:=ISERROR(#N/A)", "bool", "True")]
    [InlineData("error", "of:=ISERR(#N/A)", "bool", "False")]
    [InlineData("error", "of:=ISNA(#N/A)", "bool", "True")]
    [InlineData("error", "of:=ERROR.TYPE(#DIV/0!)", "number", "2")]
    [InlineData("error", "of:=ERROR.TYPE(#N/A)", "number", "7")]
    [InlineData("error", "of:=SUM(1;#DIV/0!;2)", "error", "#DIV/0!")]
    [InlineData("error", "of:=IF(TRUE();10;1/0)", "number", "10")]
    [InlineData("error", "of:=IF(FALSE();1/0;20)", "number", "20")]
    [InlineData("variance", "of:=VAR(2;4;4;4;5;5;7;9)", "number", "4.571428571428571")]
    [InlineData("variance", "of:=VARP(2;4;4;4;5;5;7;9)", "number", "4")]
    [InlineData("variance", "of:=STDEVP(2;4;4;4;5;5;7;9)", "number", "2")]
    [InlineData("variance", "of:=VAR(5)", "error", "#DIV/0!")]
    [InlineData("function", "of:=INT(-1.1)", "number", "-2")]
    [InlineData("function", "of:=MOD(-3;2)", "number", "1")]
    [InlineData("function", "of:=MOD(3;-2)", "number", "-1")]
    [InlineData("function", "of:=MID(\"OpenFormula\";5;4)", "string", "Form")]
    [InlineData("function", "of:=SUBSTITUTE(\"banana\";\"a\";\"o\";2)", "string", "banona")]
    [InlineData("function", "of:=CHOOSE(2;\"alpha\";\"beta\";\"gamma\")", "string", "beta")]
    [InlineData("function", "of:=CHOOSE(4;\"a\";\"b\")", "error", "#VALUE!")]
    public void EdgeCaseOracleMatchesOpenFormulaSemantics(
        string category,
        string formula,
        string expectedType,
        string expectedValue)
    {
        _ = category;
        var evaluator = new DefaultFormulaEvaluator();
        object actual = evaluator.Evaluate(formula, new EmptyEdgeEvaluationContext());

        switch (expectedType)
        {
            case "number":
                double actualNumber = Assert.IsType<double>(actual);
                double expectedNumber = double.Parse(
                    expectedValue,
                    System.Globalization.CultureInfo.InvariantCulture);
                Assert.True(
                    Math.Abs(expectedNumber - actualNumber) < 1e-12,
                    $"Formula '{formula}' expected {expectedNumber}, got {actualNumber}.");
                break;

            case "bool":
                bool actualBool = Assert.IsType<bool>(actual);
                Assert.Equal(bool.Parse(expectedValue), actualBool);
                break;

            case "string":
                string actualString = Assert.IsType<string>(actual);
                Assert.Equal(expectedValue, actualString);
                break;

            case "error":
                OdfFormulaError actualError = Assert.IsType<OdfFormulaError>(actual);
                Assert.Equal(expectedValue, actualError.ToErrorString());
                break;

            default:
                throw new InvalidOperationException($"Unsupported expectedType: {expectedType}");
        }
    }

    /// <summary>
    /// Verifies workbook-context blank-cell coercion, lookup functions, and criteria matching edge cases.
    /// 驗證活頁簿內容中的空白儲存格強轉、查表函式與條件準則比對邊界案例。
    /// </summary>
    [Fact]
    public void WorkbookContextBlankCoercionLookupAndCriteriaEdgeCases()
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Create();
        OdfTableSheet sheet = document.AddSheet("Data");

        // A1 刻意維持空白；A2 透過公式產生空字串 ""
        sheet.Cells["A2"].Formula = "of:=\"\"";

        // 空白 vs 空字串語意
        sheet.Cells["B1"].Formula = "of:=[.A1]+5";
        sheet.Cells["B2"].Formula = "of:=ISBLANK([.A1])";
        sheet.Cells["B3"].Formula = "of:=ISBLANK([.A2])";
        sheet.Cells["B4"].Formula = "of:=[.A1]=\"\"";
        sheet.Cells["B5"].Formula = "of:=[.A1]=0";
        sheet.Cells["B6"].Formula = "of:=ISBLANK([.D1])";
        sheet.Cells["B7"].Formula = "of:=[.A1]&\"ok\"";

        // VLOOKUP 精確與近似查表資料（D1:E4）
        sheet.Cells["D1"].CellValue = 10d;
        sheet.Cells["E1"].CellValue = "Ten";
        sheet.Cells["D2"].CellValue = 20d;
        sheet.Cells["E2"].CellValue = "Twenty";
        sheet.Cells["D3"].CellValue = 30d;
        sheet.Cells["E3"].CellValue = "Thirty";

        sheet.Cells["C1"].Formula = "of:=VLOOKUP(20;[.D1:.E3];2;0)";
        sheet.Cells["C2"].Formula = "of:=VLOOKUP(25;[.D1:.E3];2;1)";
        sheet.Cells["C3"].Formula = "of:=ISNA(VLOOKUP(25;[.D1:.E3];2;0))";
        sheet.Cells["C4"].Formula = "of:=INDEX([.E1:.E3];MATCH(30;[.D1:.D3];0))";

        // 條件準則與萬用字元資料（F1:G4）
        sheet.Cells["F1"].CellValue = "apple";
        sheet.Cells["G1"].CellValue = 10d;
        sheet.Cells["F2"].CellValue = "apricot";
        sheet.Cells["G2"].CellValue = 25d;
        sheet.Cells["F3"].CellValue = "banana";
        sheet.Cells["G3"].CellValue = 30d;

        sheet.Cells["H1"].Formula = "of:=COUNTIF([.F1:.F3];\"ap*\")";
        sheet.Cells["H2"].Formula = "of:=SUMIF([.G1:.G3];\">20\")";
        sheet.Cells["H3"].Formula = "of:=COUNTBLANK([.A1:.A2])";
        sheet.Cells["H4"].Formula = "of:=COUNTIF([.F1:.F3];\"a?ple\")";

        document.EvaluateFormulas();

        Assert.Equal(5d, Assert.IsType<double>(sheet.Cells["B1"].CellValue));
        Assert.True(Assert.IsType<bool>(sheet.Cells["B2"].CellValue));
        Assert.False(Assert.IsType<bool>(sheet.Cells["B3"].CellValue));
        Assert.True(Assert.IsType<bool>(sheet.Cells["B4"].CellValue));
        Assert.True(Assert.IsType<bool>(sheet.Cells["B5"].CellValue));
        Assert.False(Assert.IsType<bool>(sheet.Cells["B6"].CellValue));
        Assert.Equal("ok", sheet.Cells["B7"].CellValue);

        Assert.Equal("Twenty", sheet.Cells["C1"].CellValue);
        Assert.Equal("Twenty", sheet.Cells["C2"].CellValue);
        Assert.True(Assert.IsType<bool>(sheet.Cells["C3"].CellValue));
        Assert.Equal("Thirty", sheet.Cells["C4"].CellValue);

        Assert.Equal(2d, Assert.IsType<double>(sheet.Cells["H1"].CellValue));
        Assert.Equal(55d, Assert.IsType<double>(sheet.Cells["H2"].CellValue));
        Assert.Equal(2d, Assert.IsType<double>(sheet.Cells["H3"].CellValue));
        Assert.Equal(1d, Assert.IsType<double>(sheet.Cells["H4"].CellValue));
    }

    /// <summary>
    /// Verifies the OpenFormula manifest preserves honest Large conformance status and DDE security exclusion.
    /// 驗證 OpenFormula 清單誠實維持非官方 Large 宣告與 DDE 安全排除狀態。
    /// </summary>
    [Fact]
    public void OpenFormulaManifestPreservesHonestConformanceAndDdeExclusion()
    {
        string repoRoot = FindRepositoryRoot();
        string manifestPath = Path.Combine(repoRoot, "docs", "openformula-conformance-manifest.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
        JsonElement root = doc.RootElement;

        Assert.False(root.GetProperty("officialLargeConformanceClaim").GetBoolean());

        string[] excluded = root.GetProperty("securityExcludedFunctions")
            .EnumerateArray()
            .Select(item => item.GetString()!)
            .ToArray();
        Assert.Contains("DDE", excluded, StringComparer.Ordinal);

        object ddeResult = new DefaultFormulaEvaluator().Evaluate(
            "of:=DDE(\"soffice\";\"doc\";\"A1\")",
            new EmptyEdgeEvaluationContext());
        OdfFormulaError ddeError = Assert.IsType<OdfFormulaError>(ddeResult);
        Assert.Equal("#N/A", ddeError.ToErrorString());
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "OdfKit.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("找不到 repository root。");
    }

    private sealed class EmptyEdgeEvaluationContext : IEvaluationContext
    {
        public OdfCellAddress CurrentCell => default;

        public object GetCellValue(OdfCellAddress address) => 0d;

        public object[,] GetRangeValues(OdfCellRange range) => new object[0, 0];

        public string? GetCellFormula(OdfCellAddress address) => null;

        public object GetNamedRangeOrExpressionValue(string name) => OdfFormulaError.Name;
    }
}
