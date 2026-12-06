using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using OdfKit.Compliance;
using OdfKit.Core;
using Xunit;

namespace OdfKit.Tests;

/// <summary>
/// Differential tests of XML Schema datatypes and facets validated against Jing.
/// XML Schema 資料型別與 facet 的 Jing 差異測試。
/// </summary>
[Trait(TestCategories.Kind, TestCategories.Compliance)]
public class OdfDatatypeFacetDifferentialTests
{
    private static readonly Lazy<DatatypeFacetCase[]> Fixture = new(Load);

    /// <summary>
    /// Gets the datatype and facet groups covered by the fixture.
    /// 取得固定資料涵蓋的資料型別與 facet 群組。
    /// </summary>
    public static TheoryData<string> Groups { get; } = BuildGroups();

    /// <summary>
    /// The fixture file matches the SHA-256 and count recorded in its manifest.
    /// 固定資料檔的 SHA-256 與筆數與清單記錄一致。
    /// </summary>
    [Fact]
    public void FixtureMatchesItsManifest()
    {
        using Stream fixture = Resource("OdfDatatypeFacetCases.jsonl.gz");
        string actual = Convert.ToHexString(SHA256.HashData(ReadAll(fixture))).ToLowerInvariant();
        using StreamReader manifest = new(Resource("OdfDatatypeFacetCases.manifest.txt"), Encoding.UTF8);
        Assert.Equal("fixture-sha256 " + actual, manifest.ReadLine());
        int lines = 0;
        while (manifest.ReadLine() is not null)
        {
            lines++;
        }

        Assert.Equal(Fixture.Value.Length, lines);
    }

    /// <summary>
    /// Datatype and facet acceptance matches Jing across official ODF RNG and W3C XML Schema cases.
    /// 官方 ODF RNG 與 W3C XML Schema 樣本的資料型別與 facet 判定與 Jing 一致。
    /// </summary>
    /// <param name="group">The datatype/facet group identifier. / 資料型別與 facet 群組識別碼</param>
    [Theory]
    [MemberData(nameof(Groups))]
    public void DatatypeAndFacetVerdictsMatchJingOracle(string group)
    {
        List<string> failures = [];
        DatatypeFacetCase[] cases = Fixture.Value.Where(item => item.Group == group).ToArray();
        Assert.NotEmpty(cases);

        foreach (DatatypeFacetCase item in cases)
        {
            var data = new OdfSchemaPatternNode(
                OdfSchemaPatternNodeKind.Data,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                item.DataType,
                string.Empty,
                [],
                [],
                item.Parameters,
                "http://www.w3.org/2001/XMLSchema-datatypes");
            var root = new OdfSchemaPatternNode(
                OdfSchemaPatternNodeKind.Element,
                string.Empty,
                "urn:oracle",
                "value",
                string.Empty,
                string.Empty,
                string.Empty,
                [],
                [data]);
            var schema = new OdfSchemaSet(
                OdfVersion.Odf14,
                new Uri("https://www.w3.org/TR/xmlschema-2/#built-in-datatypes"),
                "2004-10-28",
                [],
                [],
                [],
                [new OdfSchemaPatternDefinition("root", [root])]);

            var element = new XElement(
                XName.Get("value", "urn:oracle"),
                new XAttribute(XNamespace.Xmlns + "p", "urn:test:prefix"),
                item.Value);
            bool expected = GetExpectedVerdict(item);
            bool actual = OdfSchemaPatternValidator.ValidateElement(element, schema, "root").IsMatch;
            if (actual != expected)
            {
                string paramText = string.Join("&", item.Parameters.Select(p => $"{p.Key}={p.Value}"));
                failures.Add($"type={item.DataType} params=[{paramText}] val={JsonSerializer.Serialize(item.Value)}: expected={expected} actual={actual}");
            }

            if (item.Parameters.Count > 0 && item.Parameters.All(p => p.Key == "enumeration"))
            {
                var valueChoice = new OdfSchemaPatternNode(
                    OdfSchemaPatternNodeKind.Choice,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    [],
                    item.Parameters.Select(p => new OdfSchemaPatternNode(
                        OdfSchemaPatternNodeKind.Value,
                        string.Empty,
                        string.Empty,
                        string.Empty,
                        string.Empty,
                        item.DataType,
                        p.Value,
                        [],
                        [],
                        [],
                        "http://www.w3.org/2001/XMLSchema-datatypes")).ToArray());
                var choiceRoot = new OdfSchemaPatternNode(
                    OdfSchemaPatternNodeKind.Element,
                    string.Empty,
                    "urn:oracle",
                    "value",
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    [],
                    [valueChoice]);
                var choiceSchema = new OdfSchemaSet(
                    OdfVersion.Odf14,
                    new Uri("https://www.w3.org/TR/xmlschema-2/#built-in-datatypes"),
                    "2004-10-28",
                    [],
                    [],
                    [],
                    [new OdfSchemaPatternDefinition("root", [choiceRoot])]);
                bool choiceActual = OdfSchemaPatternValidator.ValidateElement(element, choiceSchema, "root").IsMatch;
                if (choiceActual != expected)
                {
                    string paramText = string.Join("&", item.Parameters.Select(p => $"{p.Key}={p.Value}"));
                    failures.Add($"[choice-value] type={item.DataType} params=[{paramText}] val={JsonSerializer.Serialize(item.Value)}: expected={expected} actual={choiceActual}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(20)));
    }

    private static bool GetExpectedVerdict(DatatypeFacetCase item)
    {
        // Jing 內建的 com.thaiopensource.datatype.xsd 在三處偏離 W3C XML Schema Part 2 §3.2.7～3.2.9：
        // (1) 拒絕合法的 -14:00 時區、(2) 拒絕合法的 24:00:00 日末時間、(3) 接受小數點後零位數字（00:00:00.）。
        // OdfKit 依循 W3C XML Schema 規格與既有日期時間合規測試，故在此明示三項已知 Jing 偏差。
        if (item.DataType == "date" && item.Value == "2026-12-06-14:00")
        {
            return true;
        }

        if (item.DataType == "time" && item.Value == "24:00:00")
        {
            return true;
        }

        if (item.DataType == "dateTime")
        {
            if (item.Value == "2026-12-06T24:00:00Z")
            {
                return true;
            }

            if (item.Value == "2026-12-06T00:00:00.")
            {
                return false;
            }
        }

        return item.Expected;
    }

    private static TheoryData<string> BuildGroups()
    {
        TheoryData<string> data = [];
        foreach (string group in Fixture.Value.Select(item => item.Group).Distinct().OrderBy(name => name, StringComparer.Ordinal))
        {
            data.Add(group);
        }

        return data;
    }

    private static DatatypeFacetCase[] Load()
    {
        using Stream resource = Resource("OdfDatatypeFacetCases.jsonl.gz");
        using GZipStream gzip = new(resource, CompressionMode.Decompress);
        using StreamReader reader = new(gzip, Encoding.UTF8);
        List<DatatypeFacetCase> cases = [];
        while (reader.ReadLine() is { } line)
        {
            JsonElement row = JsonDocument.Parse(line).RootElement;
            string group = row[0].GetString()!;
            string dataType = row[1].GetString()!;
            List<KeyValuePair<string, string>> parameters = [];
            foreach (JsonElement pair in row[2].EnumerateArray())
            {
                parameters.Add(new KeyValuePair<string, string>(pair[0].GetString()!, pair[1].GetString()!));
            }

            string value = row[3].GetString()!;
            bool expected = row[4].GetBoolean();
            cases.Add(new DatatypeFacetCase(group, dataType, parameters, value, expected));
        }

        return cases.ToArray();
    }

    private static Stream Resource(string name)
    {
        Stream? resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        Assert.NotNull(resource);
        return resource;
    }

    private static byte[] ReadAll(Stream stream)
    {
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private sealed record DatatypeFacetCase(
        string Group,
        string DataType,
        IReadOnlyList<KeyValuePair<string, string>> Parameters,
        string Value,
        bool Expected);
}
