using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OdfKit.Compliance;
using OdfKit.Core;
using Xunit;

namespace OdfKit.Tests;

/// <summary>
/// Differential tests of attribute definitions: every instance was accepted or rejected by Jing against the official schema.
/// 屬性定義的差異測試：每個實例都經 Jing 依官方 schema 判定接受或拒絕。
/// </summary>
[Trait(TestCategories.Kind, TestCategories.Compliance)]
public class OdfAttributeDefinitionConformanceTests
{
    private static readonly Lazy<(string Namespaces, AttributeCase[] Cases)> Fixture = new(Load);

    /// <summary>
    /// Gets the group and version pairs covered by the fixture.
    /// 取得固定資料涵蓋的群組與版本組合。
    /// </summary>
    public static TheoryData<string, string> GroupVersions { get; } = BuildGroupVersions();

    /// <summary>
    /// The fixture file is exactly the one recorded in the manifest.
    /// 固定資料檔與清單記錄的完全相同。
    /// </summary>
    [Fact]
    public void FixtureMatchesItsManifest()
    {
        using Stream fixture = Resource("OdfAttributeCases.jsonl.gz");
        string actual = Convert.ToHexString(SHA256.HashData(ReadAll(fixture))).ToLowerInvariant();
        using StreamReader manifest = new(Resource("OdfAttributeCases.manifest.txt"), Encoding.UTF8);
        Assert.Equal("fixture-sha256 " + actual, manifest.ReadLine());
        int lines = 0;
        while (manifest.ReadLine() is not null)
            lines++;
        Assert.Equal(Fixture.Value.Cases.Length, lines);
    }

    /// <summary>
    /// Instances that the official schema accepts are also accepted by the validator.
    /// 官方 schema 接受的實例，驗證器也接受。
    /// </summary>
    /// <param name="group">The semantic group identifier. / 語意群組識別碼。</param>
    /// <param name="version">The ODF version label. / ODF 版本標籤。</param>
    [Theory]
    [MemberData(nameof(GroupVersions))]
    public void ValidAttributeValuesAreAccepted(string group, string version)
    {
        List<string> failures = [];
        AttributeCase[] cases = Cases(group, version);
        Assert.NotEmpty(cases);
        foreach (AttributeCase item in cases)
            foreach (OdfComplianceProfile profile in Profiles(version))
            {
                OdfValidationReport report = Validate(item, item.Value, profile);
                if (HasUnexpectedBlockingIssues(report))
                    failures.Add($"{item.Attribute} on {item.Carrier}={item.Value}: " + string.Join(";", report.Issues.Take(2).Select(issue => issue.RuleId + ":" + issue.Message)));
            }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Select(failure => failure.Length > 300 ? failure[..300] : failure).Distinct().Take(10)));
    }

    /// <summary>
    /// Values that the official schema rejects are also rejected by the validator.
    /// 官方 schema 拒絕的值，驗證器也拒絕。
    /// </summary>
    /// <param name="group">The semantic group identifier. / 語意群組識別碼。</param>
    /// <param name="version">The ODF version label. / ODF 版本標籤。</param>
    [Theory]
    [MemberData(nameof(GroupVersions))]
    public void InvalidAttributeValuesAreRejected(string group, string version)
    {
        List<string> failures = [];
        foreach (AttributeCase item in Cases(group, version).Where(item => item.Invalid is not null))
            foreach (OdfComplianceProfile profile in Profiles(version))
                if (!Validate(item, item.Invalid!, profile).Issues.Any(issue => issue.RuleId == "ODF3101"))
                    failures.Add($"{item.Attribute} on {item.Carrier}={item.Invalid} accepted");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Distinct().Take(10)));
    }

    /// <summary>
    /// Omitting an attribute is judged exactly as the official schema judges it: optional attributes may be absent and required ones may not.
    /// 省略屬性的判定與官方 schema 相同：可選屬性可以缺省，必要屬性不可缺省。
    /// </summary>
    /// <param name="group">The semantic group identifier. / 語意群組識別碼。</param>
    /// <param name="version">The ODF version label. / ODF 版本標籤。</param>
    [Theory]
    [MemberData(nameof(GroupVersions))]
    public void OmittedAttributesFollowTheSchema(string group, string version)
    {
        List<string> failures = [];
        foreach (AttributeCase item in Cases(group, version).Where(item => item.AbsentValid is not null))
            foreach (OdfComplianceProfile profile in Profiles(version))
            {
                OdfValidationReport report = Validate(item, null, profile);
                // 官方 schema 接受時，驗證器可再依規範文字的條件（其他規則編號）拒絕，但不得出現 schema 錯誤。
                bool schemaRejected = report.Issues.Any(issue => issue.RuleId == "ODF3101");
                if (schemaRejected == item.AbsentValid)
                    failures.Add($"{item.Attribute} omitted on {item.Carrier}: schema {(item.AbsentValid == true ? "accepts" : "rejects")} but the validator disagrees");
            }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Distinct().Take(10)));
    }

    /// <summary>
    /// Every defined value of an enumerated attribute that the official schema accepts is accepted by the validator.
    /// 列舉屬性中官方 schema 接受的每個定義值，驗證器也接受。
    /// </summary>
    /// <param name="group">The semantic group identifier. / 語意群組識別碼。</param>
    /// <param name="version">The ODF version label. / ODF 版本標籤。</param>
    [Theory]
    [MemberData(nameof(GroupVersions))]
    public void DefinedValuesAreAccepted(string group, string version)
    {
        List<string> failures = [];
        foreach (AttributeCase item in Cases(group, version))
            foreach (string value in item.ExtraValues)
                foreach (OdfComplianceProfile profile in Profiles(version))
                {
                    OdfValidationReport report = Validate(item, value, profile);
                    if (HasUnexpectedBlockingIssues(report))
                        failures.Add($"{item.Attribute} on {item.Carrier}={value}: " + string.Join(";", report.Issues.Take(2).Select(issue => issue.RuleId + ":" + issue.Message)));
                }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Select(failure => failure.Length > 300 ? failure[..300] : failure).Distinct().Take(10)));
    }

    private static bool HasUnexpectedBlockingIssues(OdfValidationReport report) =>
        // 差異固定檔係以 Jing -i 產生並於獨立載體上使用佔位符參照（IDREF="i1"、樣式 "S1" 等），
        // 因此於文法差異斷言中排除參照目標規則（ODF3144／ODF3147～ODF3150），其餘阻擋錯誤仍維持嚴格檢查。
        report.Issues.Any(issue => issue.Severity is OdfIssueSeverity.Error or OdfIssueSeverity.Fatal &&
            issue.RuleId is not ("ODF3144" or "ODF3147" or "ODF3148" or "ODF3149" or "ODF3150"));

    private static TheoryData<string, string> BuildGroupVersions()
    {
        TheoryData<string, string> data = [];
        foreach ((string group, string version) in Fixture.Value.Cases.Select(item => (item.Group, item.Version)).Distinct().OrderBy(pair => pair.Group, StringComparer.Ordinal).ThenBy(pair => pair.Version, StringComparer.Ordinal))
            data.Add(group, version);
        return data;
    }

    private static AttributeCase[] Cases(string group, string version) => Fixture.Value.Cases.Where(item => item.Group == group && item.Version == version).ToArray();

    private static OdfValidationReport Validate(AttributeCase item, string? value, OdfComplianceProfile profile)
    {
        string body = item.Value == value
            ? item.Body
            : item.Body.Replace($" {item.Attribute}=\"{Escape(item.Value)}\"", value is null ? string.Empty : $" {item.Attribute}=\"{Escape(value)}\"", StringComparison.Ordinal);
        if (item.Kind == "base")
            return ValidatePackage(item, body, profile);
        string extension = item.Kind switch
        {
            "spreadsheet" => "x.fods",
            "presentation" => "x.fodp",
            "graphics" => "x.fodg",
            "chart" => "x.fodc",
            "image" => "x.fodi",
            _ => "x.fodt"
        };
        string xml = $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document{Fixture.Value.Namespaces} office:mimetype=\"application/vnd.oasis.opendocument.{item.Kind}\" office:version=\"{item.Version}\">{body}</office:document>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        return OdfValidator.Validate(input, extension, profile);
    }

    private static OdfValidationReport ValidatePackage(AttributeCase item, string body, OdfComplianceProfile profile)
    {
        string content = $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-content{Fixture.Value.Namespaces} office:version=\"{item.Version}\">{body}</office:document-content>";
        string manifest = $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\" manifest:version=\"{item.Version}\"><manifest:file-entry manifest:full-path=\"/\" manifest:media-type=\"application/vnd.oasis.opendocument.base\" manifest:version=\"{item.Version}\"/><manifest:file-entry manifest:full-path=\"content.xml\" manifest:media-type=\"text/xml\"/></manifest:manifest>";
        using MemoryStream zip = new();
        using (ZipArchive archive = new(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(archive, "mimetype", "application/vnd.oasis.opendocument.base", CompressionLevel.NoCompression);
            Write(archive, "META-INF/manifest.xml", manifest, CompressionLevel.Optimal);
            Write(archive, "content.xml", content, CompressionLevel.Optimal);
        }
        zip.Position = 0;
        using OdfPackage package = OdfPackage.Open(zip);
        return OdfPackageValidator.Validate(package, profile);
    }

    private static void Write(ZipArchive archive, string name, string text, CompressionLevel level)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name, level);
        using Stream stream = entry.Open();
        byte[] bytes = new UTF8Encoding(false).GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string Escape(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal);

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

    private static (string Namespaces, AttributeCase[] Cases) Load()
    {
        using Stream resource = Resource("OdfAttributeCases.jsonl.gz");
        using GZipStream gzip = new(resource, CompressionMode.Decompress);
        using StreamReader reader = new(gzip, Encoding.UTF8);
        string namespaces = JsonDocument.Parse(reader.ReadLine()!).RootElement.GetProperty("namespaces").GetString()!;
        List<AttributeCase> cases = [];
        while (reader.ReadLine() is { } line)
        {
            JsonElement row = JsonDocument.Parse(line).RootElement;
            cases.Add(new AttributeCase(row[0].GetString()!, row[1].GetString()!, row[2].GetString()!, row[3].GetString()!, row[4].GetString()!, row[5].GetString()!, row[6].ValueKind == JsonValueKind.Null ? null : row[6].GetString(), row[7].GetString()!, row[8].ValueKind == JsonValueKind.Null ? null : row[8].GetBoolean(), row[9].EnumerateArray().Select(value => value.GetString()!).ToArray()));
        }
        return (namespaces, cases.ToArray());
    }

    private static OdfComplianceProfile[] Profiles(string version) => version switch
    {
        "1.1" => [OdfComplianceProfiles.OasisOdf11],
        "1.2" => [OdfComplianceProfiles.OasisOdf12Strict, OdfComplianceProfiles.OasisOdf12Extended],
        "1.3" => [OdfComplianceProfiles.OasisOdf13Strict, OdfComplianceProfiles.OasisOdf13Extended],
        _ => [OdfComplianceProfiles.OasisOdf14Strict, OdfComplianceProfiles.OasisOdf14Extended]
    };

    private sealed record AttributeCase(string Group, string Version, string Attribute, string Carrier, string Kind, string Value, string? Invalid, string Body, bool? AbsentValid, string[] ExtraValues);
}
