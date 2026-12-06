using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using OdfKit.Core;
using OdfKit.DOM;
using OdfKit.Text;

namespace OdfKit.Export;

/// <summary>
/// Exports ODF text documents to HTML.
/// 將 TextDocument 匯出為 HTML 的工具類別。
/// </summary>
/// <remarks>
/// 以 <see cref="StringBuilder"/> 直接輸出 HTML，避免 AngleSharp 雙重 DOM 配置（PERF-4e）。
/// </remarks>
public static class OdfHtmlExporter
{
    /// <summary>
    /// Exports HTML to a caller-owned stream.
    /// 將 HTML 匯出至呼叫端擁有的資料流。
    /// </summary>
    public static OdfExportReport ExportToStream(TextDocument document, Stream destination, OdfHtmlExportOptions? options) =>
        OdfManagedExportWriter.Write(destination, Export(document, options), OdfExportFormat.Html, "managed-html");

    /// <summary>
    /// Exports HTML asynchronously to a caller-owned stream.
    /// 將 HTML 非同步匯出至呼叫端擁有的資料流。
    /// </summary>
    public static Task<OdfExportReport> ExportToStreamAsync(TextDocument document, Stream destination, OdfHtmlExportOptions? options, CancellationToken cancellationToken) =>
        OdfManagedExportWriter.WriteAsync(destination, Export(document, options), OdfExportFormat.Html, "managed-html", cancellationToken);

    /// <summary>
    /// Exports HTML to a file path.
    /// 將 HTML 匯出至檔案路徑。
    /// </summary>
    public static OdfExportReport ExportToPath(TextDocument document, string path, OdfHtmlExportOptions? options) =>
        OdfManagedExportWriter.WritePath(path, Export(document, options), OdfExportFormat.Html, "managed-html");

    /// <summary>
    /// Exports HTML asynchronously to a file path.
    /// 將 HTML 非同步匯出至檔案路徑。
    /// </summary>
    public static Task<OdfExportReport> ExportToPathAsync(TextDocument document, string path, OdfHtmlExportOptions? options, CancellationToken cancellationToken) =>
        OdfManagedExportWriter.WritePathAsync(path, Export(document, options), OdfExportFormat.Html, "managed-html", cancellationToken);

    private const string DefaultCss =
        "body{font-family:sans-serif;line-height:1.6;margin:2rem;}" +
        "h1,h2,h3,h4,h5,h6{margin-top:1.2em;margin-bottom:0.4em;}" +
        "p{margin:0.5em 0;}" +
        "table{border-collapse:collapse;width:100%;}" +
        "td,th{border:1px solid #ccc;padding:0.4em 0.8em;}" +
        "th{background:#f0f0f0;}" +
        "aside.odf-annotation{border-left:3px solid #f0b429;background:#fffbea;padding:0.5em 0.8em;margin:0.6em 0;font-size:0.92em;}" +
        "span.odf-annotation{background:#fff3bf;border-bottom:1px dotted #d97706;padding:0 0.25em;font-size:0.9em;}" +
        ".odf-textbox{border:1px solid #cbd5e1;padding:0.5em 0.8em;margin:0.6em 0;}" +
        ".odf-shape-block{margin:0.6em 0;}" +
        "svg.odf-shape{vertical-align:middle;max-width:100%;}" +
        "figure.odf-chart{margin:0.8em 0;}" +
        "svg.odf-chart-svg{display:block;max-width:100%;height:auto;border:1px solid #e2e8f0;background:#ffffff;}";

    /// <summary>
    /// Exports the specified text document as HTML.
    /// 將 TextDocument 匯出為 HTML 字串。
    /// </summary>
    /// <param name="document">The source or target object. / 來源文字文件</param>
    /// <param name="options">The value to use. / HTML 匯出選項；若為 null 則使用預設值</param>
    /// <returns>The result. / HTML 內容字串</returns>
    /// <exception cref="ArgumentNullException">Thrown when the documented condition occurs. / 當 document 為 null 時引發</exception>
    public static string Export(TextDocument document, OdfHtmlExportOptions? options = null)
    {
        global::OdfKit.Internal.OdfThrowHelper.ThrowIfNull(document, nameof(document));
        options ??= new OdfHtmlExportOptions();

        var sb = new StringBuilder(4096);
        if (options.FullPage)
        {
            sb.Append("<!DOCTYPE html>\n<html><head>");
            sb.Append("<meta charset=\"");
            sb.Append(WebUtility.HtmlEncode(options.Charset));
            sb.Append("\">");

            if (!string.IsNullOrEmpty(options.Title))
            {
                sb.Append("<title>");
                sb.Append(WebUtility.HtmlEncode(options.Title));
                sb.Append("</title>");
            }

            if (options.InlineStyles)
            {
                sb.Append("<style>");
                sb.Append(DefaultCss);
                sb.Append("</style>");
            }

            sb.Append("</head><body>");
            ConvertBodyNodes(document, document.BodyTextRoot, sb);
            sb.Append("</body></html>");
            return sb.ToString();
        }

        ConvertBodyNodes(document, document.BodyTextRoot, sb);
        return sb.ToString();
    }

    private const int MaxRepeatedCells = 200;
    private const int MaxEmbeddedImageBytes = 5 * 1024 * 1024;
    private const double DefaultShapeWidthPoints = 72.0;
    private const double DefaultShapeHeightPoints = 36.0;

    private static void ConvertBodyNodes(TextDocument document, OdfNode odfNode, StringBuilder sb, bool inAnnotation = false)
    {
        foreach (var child in odfNode.Children)
        {
            ConvertBodyNode(document, child, sb, inAnnotation);
        }
    }

    private static void ConvertBodyNode(TextDocument document, OdfNode child, StringBuilder sb, bool inAnnotation = false)
    {
        if (child.NodeType != OdfNodeType.Element)
        {
            return;
        }

        if (child.NamespaceUri == OdfNamespaces.Dc)
        {
            return;
        }

        if (child.NamespaceUri == OdfNamespaces.Office)
        {
            if (child.LocalName == "annotation" && !inAnnotation)
            {
                AppendBlockAnnotation(document, child, sb);
            }

            return;
        }

        if (child.NamespaceUri == OdfNamespaces.Draw)
        {
            ConvertDrawBlockNode(document, child, sb, inAnnotation);
            return;
        }

        if (child.NamespaceUri == OdfNamespaces.Table)
        {
            if (child.LocalName == "table")
            {
                ConvertTable(document, child, sb, inAnnotation);
            }

            return;
        }

        if (child.NamespaceUri != OdfNamespaces.Text)
        {
            ConvertBodyNodes(document, child, sb, inAnnotation);
            return;
        }

        switch (child.LocalName)
        {
            case "h":
                {
                    int level = int.TryParse(child.GetAttribute("outline-level", OdfNamespaces.Text), out int l) ? l : 1;
                    level = level < 1 ? 1 : (level > 6 ? 6 : level);
                    sb.Append('<').Append('h').Append(level);
                    AppendBlockStyleAttribute(document, child, sb);
                    sb.Append('>');
                    ConvertParagraphContent(document, child, sb, inAnnotation);
                    sb.Append("</h").Append(level).Append('>');
                    break;
                }
            case "p":
                {
                    sb.Append("<p");
                    AppendBlockStyleAttribute(document, child, sb);
                    sb.Append('>');
                    ConvertParagraphContent(document, child, sb, inAnnotation);
                    sb.Append("</p>");
                    break;
                }
            case "list":
                ConvertList(document, child, sb, 0, null, inAnnotation);
                break;
            case "tracked-changes":
            case "table-of-content-source":
            case "alphabetical-index-source":
            case "user-index-source":
                break;
            default:
                // 區段、目錄、索引等容器：輸出其內容（目錄項目與索引本文）。
                ConvertBodyNodes(document, child, sb, inAnnotation);
                break;
        }
    }

    // ---------- 清單 ----------

    /// <summary>
    /// 轉換 <c>text:list</c>：依清單樣式決定 <c>ul</c> 或 <c>ol</c>（取該層的樣式），項目內的段落、巢狀清單與表格依序輸出。
    /// </summary>
    private static void ConvertList(TextDocument document, OdfNode list, StringBuilder sb, int level, string? inheritedStyleName, bool inAnnotation = false)
    {
        string? styleName = list.GetAttribute("style-name", OdfNamespaces.Text) ?? inheritedStyleName;
        OdfNode? levelStyle = FindListLevelStyle(document, styleName, level + 1);
        bool ordered = levelStyle is not null && levelStyle.LocalName == "list-level-style-number";

        sb.Append(ordered ? "<ol" : "<ul");
        if (ordered)
        {
            string format = levelStyle!.GetAttribute("num-format", OdfNamespaces.Style) ?? "1";
            string? type = format switch
            {
                "a" => "a",
                "A" => "A",
                "i" => "i",
                "I" => "I",
                _ => null,
            };
            if (type is not null)
            {
                sb.Append(" type=\"").Append(type).Append('"');
            }

            string? start = levelStyle.GetAttribute("start-value", OdfNamespaces.Text);
            if (int.TryParse(start, out int startValue) && startValue > 1)
            {
                sb.Append(" start=\"").Append(startValue).Append('"');
            }
        }

        sb.Append('>');
        foreach (OdfNode item in list.Children)
        {
            if (item.NamespaceUri != OdfNamespaces.Text || (item.LocalName != "list-item" && item.LocalName != "list-header"))
            {
                continue;
            }

            sb.Append("<li>");
            bool firstBlock = true;
            foreach (OdfNode content in item.Children)
            {
                if (content.NodeType != OdfNodeType.Element)
                {
                    continue;
                }

                if (content.NamespaceUri == OdfNamespaces.Text && content.LocalName == "list")
                {
                    ConvertList(document, content, sb, level + 1, styleName, inAnnotation);
                }
                else if (content.NamespaceUri == OdfNamespaces.Text && (content.LocalName == "p" || content.LocalName == "h"))
                {
                    // 項目的第一個段落直接內嵌在 li 中；之後的段落才各自成為區塊，避免每個項目多出一個空白段距。
                    if (firstBlock)
                    {
                        ConvertParagraphContent(document, content, sb, inAnnotation);
                    }
                    else
                    {
                        sb.Append("<p>");
                        ConvertParagraphContent(document, content, sb, inAnnotation);
                        sb.Append("</p>");
                    }

                    firstBlock = false;
                }
                else
                {
                    ConvertBodyNode(document, content, sb, inAnnotation);
                    firstBlock = false;
                }
            }

            sb.Append("</li>");
        }

        sb.Append(ordered ? "</ol>" : "</ul>");
    }

    private static OdfNode? FindListLevelStyle(TextDocument document, string? styleName, int level)
    {
        if (string.IsNullOrEmpty(styleName))
        {
            return null;
        }

        foreach (OdfNode root in new[] { document.ContentDom, document.StylesDom })
        {
            foreach (OdfNode section in root.Children)
            {
                if (section.NamespaceUri != OdfNamespaces.Office
                    || (section.LocalName != "automatic-styles" && section.LocalName != "styles"))
                {
                    continue;
                }

                foreach (OdfNode listStyle in section.Children)
                {
                    if (listStyle.NamespaceUri != OdfNamespaces.Text
                        || listStyle.LocalName != "list-style"
                        || listStyle.GetAttribute("name", OdfNamespaces.Style) != styleName)
                    {
                        continue;
                    }

                    string wanted = level.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    foreach (OdfNode levelStyle in listStyle.Children)
                    {
                        if (levelStyle.LocalName.StartsWith("list-level-style-", System.StringComparison.Ordinal)
                            && levelStyle.GetAttribute("level", OdfNamespaces.Text) == wanted)
                        {
                            return levelStyle;
                        }
                    }
                }
            }
        }

        return null;
    }

    // ---------- 表格 ----------

    /// <summary>
    /// 轉換 <c>table:table</c>：標題列輸出為 <c>th</c>，合併儲存格轉為 <c>colspan</c>、<c>rowspan</c>，
    /// 被覆蓋的儲存格略過，重複列與重複欄展開（有上限，避免整列重複數百萬次的空白列）。
    /// </summary>
    private static void ConvertTable(TextDocument document, OdfNode table, StringBuilder sb, bool inAnnotation = false)
    {
        sb.Append("<table>");
        foreach (OdfNode part in table.Children)
        {
            if (part.NamespaceUri != OdfNamespaces.Table)
            {
                continue;
            }

            if (part.LocalName == "table-header-rows")
            {
                sb.Append("<thead>");
                foreach (OdfNode row in part.Children)
                {
                    ConvertTableRow(document, row, sb, header: true, inAnnotation);
                }

                sb.Append("</thead>");
            }
            else if (part.LocalName == "table-rows" || part.LocalName == "table-row-group")
            {
                foreach (OdfNode row in part.Children)
                {
                    ConvertTableRow(document, row, sb, header: false, inAnnotation);
                }
            }
            else if (part.LocalName == "table-row")
            {
                ConvertTableRow(document, part, sb, header: false, inAnnotation);
            }
        }

        sb.Append("</table>");
    }

    private static void ConvertTableRow(TextDocument document, OdfNode row, StringBuilder sb, bool header, bool inAnnotation = false)
    {
        if (row.NamespaceUri != OdfNamespaces.Table || row.LocalName != "table-row")
        {
            return;
        }

        int repeat = ReadRepeat(row, "number-rows-repeated", MaxRepeatedCells);
        var cells = new StringBuilder();
        bool anyContent = false;
        foreach (OdfNode cell in row.Children)
        {
            if (cell.NamespaceUri != OdfNamespaces.Table)
            {
                continue;
            }

            if (cell.LocalName == "covered-table-cell")
            {
                continue;
            }

            if (cell.LocalName != "table-cell")
            {
                continue;
            }

            int columnRepeat = ReadRepeat(cell, "number-columns-repeated", MaxRepeatedCells);
            var cellHtml = new StringBuilder();
            ConvertBodyNodes(document, cell, cellHtml, inAnnotation);
            if (cellHtml.Length > 0)
            {
                anyContent = true;
            }

            string tag = header ? "th" : "td";
            for (int copy = 0; copy < columnRepeat; copy++)
            {
                cells.Append('<').Append(tag);
                AppendSpanAttribute(cell, "number-columns-spanned", "colspan", cells);
                AppendSpanAttribute(cell, "number-rows-spanned", "rowspan", cells);
                cells.Append('>').Append(cellHtml).Append("</").Append(tag).Append('>');
            }
        }

        // 只含空白儲存格的重複列（試算表風格的尾端空列）不輸出。
        if (!anyContent && repeat > 1)
        {
            return;
        }

        for (int copy = 0; copy < repeat; copy++)
        {
            sb.Append("<tr>").Append(cells).Append("</tr>");
        }
    }

    private static int ReadRepeat(OdfNode node, string attribute, int limit)
    {
        string? text = node.GetAttribute(attribute, OdfNamespaces.Table);
        return int.TryParse(text, out int value) && value > 1 ? System.Math.Min(value, limit) : 1;
    }

    private static void AppendSpanAttribute(OdfNode cell, string odfAttribute, string htmlAttribute, StringBuilder sb)
    {
        if (int.TryParse(cell.GetAttribute(odfAttribute, OdfNamespaces.Table), out int span) && span > 1)
        {
            sb.Append(' ').Append(htmlAttribute).Append("=\"").Append(span).Append('"');
        }
    }

    // ---------- 行內內容 ----------

    private static void ConvertParagraphContent(TextDocument document, OdfNode para, StringBuilder sb, bool inAnnotation = false)
    {
        bool wroteContent = false;
        foreach (var child in para.Children)
        {
            if (child.NodeType == OdfNodeType.Text)
            {
                AppendEncodedText(sb, child.TextContent);
                wroteContent = true;
                continue;
            }

            if (child.NamespaceUri == OdfNamespaces.Office)
            {
                if (child.LocalName == "annotation" && !inAnnotation)
                {
                    wroteContent |= AppendInlineAnnotation(document, child, sb);
                }

                continue;
            }

            if (child.NamespaceUri != OdfNamespaces.Text)
            {
                if (child.NamespaceUri == OdfNamespaces.Draw)
                {
                    if (child.LocalName == "frame")
                    {
                        if (TryAppendChart(document, child, sb, wrapFigure: true))
                        {
                            wroteContent = true;
                        }
                        else if (!AppendImage(document, child, sb))
                        {
                            wroteContent |= AppendInlineTextBox(document, child, sb, inAnnotation);
                        }
                        else
                        {
                            wroteContent = true;
                        }
                    }
                    else if (IsSupportedBasicShape(child.LocalName))
                    {
                        wroteContent |= AppendShape(document, child, sb);
                    }
                }

                continue;
            }

            switch (child.LocalName)
            {
                case "span":
                    sb.Append("<span");
                    AppendInlineStyleAttribute(document, child, sb);
                    sb.Append('>');
                    ConvertParagraphContent(document, child, sb, inAnnotation);
                    sb.Append("</span>");
                    wroteContent = true;
                    break;
                case "a":
                    {
                        string? href = child.GetAttribute("href", OdfNamespaces.XLink);
                        if (IsSafeHref(href))
                        {
                            sb.Append("<a href=\"").Append(WebUtility.HtmlEncode(href!)).Append("\">");
                            ConvertParagraphContent(document, child, sb, inAnnotation);
                            sb.Append("</a>");
                        }
                        else
                        {
                            // 目標為 javascript: 等不安全的協定時只保留連結文字。
                            ConvertParagraphContent(document, child, sb, inAnnotation);
                        }

                        wroteContent = true;
                        break;
                    }
                case "s":
                    {
                        int count = int.TryParse(child.GetAttribute("c", OdfNamespaces.Text), out int c) && c > 0 ? System.Math.Min(c, 1000) : 1;
                        for (int index = 0; index < count; index++)
                        {
                            sb.Append("&nbsp;");
                        }

                        wroteContent = true;
                        break;
                    }
                case "tab":
                    sb.Append("<span style=\"white-space:pre\">\t</span>");
                    wroteContent = true;
                    break;
                case "line-break":
                    sb.Append("<br>");
                    wroteContent = true;
                    break;
                case "bookmark":
                case "bookmark-start":
                    {
                        string? name = child.GetAttribute("name", OdfNamespaces.Text);
                        if (!string.IsNullOrEmpty(name))
                        {
                            sb.Append("<a id=\"").Append(WebUtility.HtmlEncode(name!)).Append("\"></a>");
                        }

                        break;
                    }
                case "bookmark-ref":
                case "page-number":
                case "page-count":
                case "date":
                case "time":
                case "title":
                case "subject":
                case "initial-creator":
                case "file-name":
                case "word-count":
                case "character-count":
                    // 欄位以儲存的顯示文字輸出。
                    AppendEncodedText(sb, child.TextContent);
                    wroteContent = true;
                    break;
                case "note":
                    {
                        string? noteClass = child.GetAttribute("note-class", OdfNamespaces.Text);
                        string citation = string.Empty;
                        foreach (var noteChild in child.Children)
                        {
                            if (noteChild.LocalName == "note-citation" && noteChild.NamespaceUri == OdfNamespaces.Text)
                            {
                                citation = noteChild.TextContent ?? string.Empty;
                                break;
                            }
                        }

                        sb.Append("<sup title=\"");
                        sb.Append(WebUtility.HtmlEncode(noteClass ?? string.Empty));
                        sb.Append("\">");
                        AppendEncodedText(sb, citation);
                        sb.Append("</sup>");
                        wroteContent = true;
                        break;
                    }
            }
        }

        if (!wroteContent)
        {
            AppendEncodedText(sb, para.TextContent);
        }
    }

    // 只允許網頁連結、郵件、電話與頁內錨點；相對路徑也允許。
    private static bool IsSafeHref(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return false;
        }

        string text = href!.Trim();
        int colon = text.IndexOf(':');
        if (colon < 0)
        {
            return true;
        }

        // 冒號出現在路徑、查詢或錨點之後時是相對位址的一部分。
        int separator = FirstPathSeparator(text);
        if (separator >= 0 && separator < colon)
        {
            return true;
        }

        string scheme = text.Substring(0, colon);
        return scheme.Equals("http", System.StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("https", System.StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("mailto", System.StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("tel", System.StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("ftp", System.StringComparison.OrdinalIgnoreCase);
    }

    private static int FirstPathSeparator(string text)
    {
        for (int index = 0; index < text.Length; index++)
        {
            char current = text[index];
            if (current == '/' || current == '?' || current == '#')
            {
                return index;
            }
        }

        return -1;
    }

    // 圖片以資料 URI 內嵌，輸出的 HTML 不依賴外部檔案；超過上限或讀不到時以替代文字取代。
    private static bool AppendImage(TextDocument document, OdfNode frame, StringBuilder sb)
    {
        OdfNode? image = null;
        foreach (OdfNode child in frame.Children)
        {
            if (child.NamespaceUri == OdfNamespaces.Draw && child.LocalName == "image")
            {
                image = child;
                break;
            }
        }

        if (image is null)
        {
            return false;
        }

        string alt = string.Empty;
        foreach (OdfNode child in frame.Children)
        {
            if (child.NamespaceUri == OdfNamespaces.Svg && child.LocalName == "desc")
            {
                alt = child.TextContent ?? string.Empty;
            }
        }

        string? href = image.GetAttribute("href", OdfNamespaces.XLink);
        string? source = null;
        if (!string.IsNullOrEmpty(href) && !href!.StartsWith("http", System.StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using Stream stream = document.Package.GetEntryStream(href!.TrimStart('.', '/'));
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                if (buffer.Length <= MaxEmbeddedImageBytes)
                {
                    source = "data:" + GuessImageMediaType(href) + ";base64," + System.Convert.ToBase64String(buffer.ToArray());
                }
            }
            catch (System.Exception ex) when (ex is IOException or KeyNotFoundException or System.ArgumentException or System.InvalidOperationException)
            {
                source = null;
            }
        }
        else if (IsSafeHref(href) && !string.IsNullOrEmpty(href))
        {
            source = href;
        }

        if (source is null)
        {
            AppendEncodedText(sb, alt);
            return alt.Length > 0;
        }

        sb.Append("<img src=\"").Append(WebUtility.HtmlEncode(source)).Append("\" alt=\"").Append(WebUtility.HtmlEncode(alt)).Append("\">");
        return true;
    }

    private static string GuessImageMediaType(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".svg" => "image/svg+xml",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            _ => "application/octet-stream",
        };
    }

    // 段落對齊與縮排以內嵌樣式輸出。
    private static void AppendBlockStyleAttribute(TextDocument document, OdfNode block, StringBuilder sb)
    {
        string? styleName = block.GetAttribute("style-name", OdfNamespaces.Text);
        if (string.IsNullOrWhiteSpace(styleName))
        {
            return;
        }

        var declarations = new List<string>();
        string? align = document.StyleEngine.GetStyleProperty(styleName!, "text-align", OdfNamespaces.Fo, "paragraph");
        string? htmlAlign = align switch
        {
            "center" => "center",
            "end" or "right" => "right",
            "justify" => "justify",
            _ => null,
        };
        if (htmlAlign is not null)
        {
            declarations.Add("text-align:" + htmlAlign);
        }

        if (declarations.Count == 0)
        {
            return;
        }

        sb.Append(" style=\"").Append(WebUtility.HtmlEncode(string.Join("; ", declarations))).Append('"');
    }

    private static void AppendInlineStyleAttribute(TextDocument document, OdfNode span, StringBuilder sb)
    {
        string? styleName = span.GetAttribute("style-name", OdfNamespaces.Text);
        if (string.IsNullOrWhiteSpace(styleName))
        {
            return;
        }

        var declarations = new List<string>();
        string? fontWeight = document.StyleEngine.GetStyleProperty(styleName!, "font-weight", OdfNamespaces.Fo, "text")
            ?? document.StyleEngine.GetStyleProperty(styleName!, "font-weight-asian", OdfNamespaces.Style, "text");
        if (string.Equals(fontWeight, "bold", StringComparison.OrdinalIgnoreCase))
        {
            declarations.Add("font-weight:bold");
        }

        string? fontStyle = document.StyleEngine.GetStyleProperty(styleName!, "font-style", OdfNamespaces.Fo, "text")
            ?? document.StyleEngine.GetStyleProperty(styleName!, "font-style-asian", OdfNamespaces.Style, "text");
        if (string.Equals(fontStyle, "italic", StringComparison.OrdinalIgnoreCase))
        {
            declarations.Add("font-style:italic");
        }

        string? underline = document.StyleEngine.GetStyleProperty(styleName!, "text-underline-style", OdfNamespaces.Style, "text");
        string? lineThrough = document.StyleEngine.GetStyleProperty(styleName!, "text-line-through-style", OdfNamespaces.Style, "text");
        string? decoration = BuildTextDecoration(underline, lineThrough);
        if (!string.IsNullOrWhiteSpace(decoration))
        {
            declarations.Add("text-decoration:" + decoration);
        }

        AddCssDeclaration(document, styleName!, "font-size", OdfNamespaces.Fo, "text", declarations);
        AddCssDeclaration(document, styleName!, "color", OdfNamespaces.Fo, "text", declarations);
        AddCssDeclaration(document, styleName!, "background-color", OdfNamespaces.Fo, "text", declarations);
        AddCssDeclaration(document, styleName!, "text-transform", OdfNamespaces.Fo, "text", declarations);
        AddCssDeclaration(document, styleName!, "font-variant", OdfNamespaces.Fo, "text", declarations);

        if (declarations.Count == 0)
        {
            return;
        }

        sb.Append(" style=\"");
        sb.Append(WebUtility.HtmlEncode(string.Join("; ", declarations)));
        sb.Append('"');
    }

    private static string? BuildTextDecoration(string? underline, string? lineThrough)
    {
        bool hasUnderline = !string.IsNullOrWhiteSpace(underline) &&
            !string.Equals(underline, "none", StringComparison.OrdinalIgnoreCase);
        bool hasLineThrough = !string.IsNullOrWhiteSpace(lineThrough) &&
            !string.Equals(lineThrough, "none", StringComparison.OrdinalIgnoreCase);
        if (hasUnderline && hasLineThrough)
        {
            return "underline line-through";
        }

        return hasUnderline ? "underline" : hasLineThrough ? "line-through" : null;
    }

    private static void AddCssDeclaration(TextDocument document, string styleName, string propertyName, string namespaceUri, string family, List<string> declarations)
    {
        string? value = document.StyleEngine.GetStyleProperty(styleName, propertyName, namespaceUri, family);
        if (!string.IsNullOrWhiteSpace(value))
        {
            declarations.Add(propertyName + ":" + value);
        }
    }

    // ---------- 註解與繪圖圖形 ----------

    private static void ConvertDrawBlockNode(TextDocument document, OdfNode node, StringBuilder sb, bool inAnnotation)
    {
        if (node.LocalName == "frame")
        {
            if (TryAppendChart(document, node, sb, wrapFigure: true))
            {
                return;
            }

            var imageBuilder = new StringBuilder();
            if (AppendImage(document, node, imageBuilder))
            {
                sb.Append("<p>").Append(imageBuilder).Append("</p>");
                return;
            }

            OdfNode? textBox = FindDrawChild(node, "text-box");
            if (textBox is not null)
            {
                sb.Append("<div class=\"odf-textbox\">");
                ConvertBodyNodes(document, textBox, sb, inAnnotation);
                sb.Append("</div>");
            }

            return;
        }

        if (IsSupportedBasicShape(node.LocalName))
        {
            sb.Append("<div class=\"odf-shape-block\">");
            AppendShape(document, node, sb);
            sb.Append("</div>");
        }
    }

    private static bool AppendInlineTextBox(TextDocument document, OdfNode frame, StringBuilder sb, bool inAnnotation)
    {
        OdfNode? textBox = FindDrawChild(frame, "text-box");
        if (textBox is null)
        {
            return false;
        }

        var inner = new StringBuilder();
        bool first = true;
        foreach (OdfNode child in textBox.Children)
        {
            if (child.NodeType != OdfNodeType.Element || child.NamespaceUri != OdfNamespaces.Text ||
                child.LocalName is not ("p" or "h"))
            {
                continue;
            }

            if (!first)
            {
                inner.Append(' ');
            }

            ConvertParagraphContent(document, child, inner, inAnnotation);
            first = false;
        }

        if (inner.Length == 0)
        {
            return false;
        }

        sb.Append("<span class=\"odf-textbox\">").Append(inner).Append("</span>");
        return true;
    }

    private static void AppendBlockAnnotation(TextDocument document, OdfNode annotation, StringBuilder sb)
    {
        (string? author, string? date) = ReadAnnotationMetadata(annotation);
        sb.Append("<aside class=\"odf-annotation\" data-odf-annotation=\"true\"");
        AppendAnnotationAttributes(author, date, sb);
        sb.Append('>');
        if (!string.IsNullOrEmpty(author) || !string.IsNullOrEmpty(date))
        {
            sb.Append("<header>");
            if (!string.IsNullOrEmpty(author))
            {
                sb.Append("<strong>").Append(WebUtility.HtmlEncode(author)).Append("</strong>");
            }

            if (!string.IsNullOrEmpty(date))
            {
                if (!string.IsNullOrEmpty(author))
                {
                    sb.Append(' ');
                }

                sb.Append("<time>").Append(WebUtility.HtmlEncode(date)).Append("</time>");
            }

            sb.Append("</header>");
        }

        ConvertBodyNodes(document, annotation, sb, inAnnotation: true);
        sb.Append("</aside>");
    }

    private static bool AppendInlineAnnotation(TextDocument document, OdfNode annotation, StringBuilder sb)
    {
        (string? author, string? date) = ReadAnnotationMetadata(annotation);
        var body = new StringBuilder();
        bool first = true;
        foreach (OdfNode child in annotation.Children)
        {
            if (child.NodeType != OdfNodeType.Element || child.NamespaceUri == OdfNamespaces.Dc)
            {
                continue;
            }

            if (child.NamespaceUri == OdfNamespaces.Text && child.LocalName is "p" or "h")
            {
                if (!first)
                {
                    body.Append(' ');
                }

                ConvertParagraphContent(document, child, body, inAnnotation: true);
                first = false;
            }
        }

        if (body.Length == 0 && string.IsNullOrEmpty(author))
        {
            return false;
        }

        sb.Append("<span class=\"odf-annotation\" data-odf-annotation=\"true\"");
        AppendAnnotationAttributes(author, date, sb);
        sb.Append('>');
        if (!string.IsNullOrEmpty(author))
        {
            sb.Append("<strong>").Append(WebUtility.HtmlEncode(author)).Append("</strong>");
            if (body.Length > 0)
            {
                sb.Append(": ");
            }
        }

        sb.Append(body);
        sb.Append("</span>");
        return true;
    }

    private static (string? Author, string? Date) ReadAnnotationMetadata(OdfNode annotation)
    {
        string? author = null;
        string? date = null;
        foreach (OdfNode child in annotation.Children)
        {
            if (child.NodeType != OdfNodeType.Element || child.NamespaceUri != OdfNamespaces.Dc)
            {
                continue;
            }

            string trimmed = (child.TextContent ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (child.LocalName == "creator" && author is null)
            {
                author = trimmed;
            }
            else if (child.LocalName == "date" && date is null)
            {
                date = trimmed;
            }
        }

        return (author, date);
    }

    private static void AppendAnnotationAttributes(string? author, string? date, StringBuilder sb)
    {
        if (!string.IsNullOrEmpty(author))
        {
            sb.Append(" data-author=\"").Append(WebUtility.HtmlEncode(author)).Append('"');
        }

        if (!string.IsNullOrEmpty(date))
        {
            sb.Append(" data-date=\"").Append(WebUtility.HtmlEncode(date)).Append('"');
        }

        string? title = BuildAnnotationTitle(author, date);
        if (!string.IsNullOrEmpty(title))
        {
            sb.Append(" title=\"").Append(WebUtility.HtmlEncode(title)).Append('"');
        }
    }

    private static string? BuildAnnotationTitle(string? author, string? date)
    {
        if (!string.IsNullOrEmpty(author) && !string.IsNullOrEmpty(date))
        {
            return author + " (" + date + ")";
        }

        return !string.IsNullOrEmpty(author) ? author : date;
    }

    private static bool IsSupportedBasicShape(string localName) =>
        localName is "rect" or "ellipse" or "circle" or "line" or "custom-shape";

    private static OdfNode? FindDrawChild(OdfNode parent, string localName)
    {
        foreach (OdfNode child in parent.Children)
        {
            if (child.NodeType == OdfNodeType.Element &&
                child.NamespaceUri == OdfNamespaces.Draw &&
                child.LocalName == localName)
            {
                return child;
            }
        }

        return null;
    }

    private static bool AppendShape(TextDocument document, OdfNode shape, StringBuilder sb)
    {
        (string fill, string stroke, string strokeWidth) = ResolveShapePresentation(document, shape);
        double width;
        double height;

        if (shape.LocalName == "line")
        {
            double rawX1 = ParseLengthToPoints(shape.GetAttribute("x1", OdfNamespaces.Svg)) ?? 0;
            double rawY1 = ParseLengthToPoints(shape.GetAttribute("y1", OdfNamespaces.Svg)) ?? 0;
            double rawX2 = ParseLengthToPoints(shape.GetAttribute("x2", OdfNamespaces.Svg)) ?? DefaultShapeWidthPoints;
            double rawY2 = ParseLengthToPoints(shape.GetAttribute("y2", OdfNamespaces.Svg)) ?? 0;
            double minX = Math.Min(rawX1, rawX2);
            double minY = Math.Min(rawY1, rawY2);
            width = Math.Max(2.0, Math.Abs(rawX2 - rawX1));
            height = Math.Max(2.0, Math.Abs(rawY2 - rawY1));
            double pad = 2.0;
            double viewWidth = width + (pad * 2);
            double viewHeight = height + (pad * 2);

            sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"odf-shape\" role=\"img\" width=\"")
                .Append(FormatSvgNumber(viewWidth)).Append("pt\" height=\"")
                .Append(FormatSvgNumber(viewHeight)).Append("pt\" viewBox=\"0 0 ")
                .Append(FormatSvgNumber(viewWidth)).Append(' ').Append(FormatSvgNumber(viewHeight)).Append("\">");
            sb.Append("<line x1=\"").Append(FormatSvgNumber(rawX1 - minX + pad))
                .Append("\" y1=\"").Append(FormatSvgNumber(rawY1 - minY + pad))
                .Append("\" x2=\"").Append(FormatSvgNumber(rawX2 - minX + pad))
                .Append("\" y2=\"").Append(FormatSvgNumber(rawY2 - minY + pad))
                .Append("\" stroke=\"").Append(stroke)
                .Append("\" stroke-width=\"").Append(strokeWidth).Append("\"/>");
            AppendShapeTextLabel(shape, sb);
            sb.Append("</svg>");
            return true;
        }

        width = ParsePositiveLengthToPoints(shape.GetAttribute("width", OdfNamespaces.Svg)) ?? DefaultShapeWidthPoints;
        height = ParsePositiveLengthToPoints(shape.GetAttribute("height", OdfNamespaces.Svg)) ?? DefaultShapeHeightPoints;
        string wStr = FormatSvgNumber(width);
        string hStr = FormatSvgNumber(height);

        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"odf-shape\" role=\"img\" width=\"")
            .Append(wStr).Append("pt\" height=\"").Append(hStr)
            .Append("pt\" viewBox=\"0 0 ").Append(wStr).Append(' ').Append(hStr).Append("\">");

        switch (shape.LocalName)
        {
            case "ellipse":
            case "circle":
                sb.Append("<ellipse cx=\"").Append(FormatSvgNumber(width / 2.0))
                    .Append("\" cy=\"").Append(FormatSvgNumber(height / 2.0))
                    .Append("\" rx=\"").Append(FormatSvgNumber(width / 2.0))
                    .Append("\" ry=\"").Append(FormatSvgNumber(height / 2.0))
                    .Append("\" fill=\"").Append(fill)
                    .Append("\" stroke=\"").Append(stroke)
                    .Append("\" stroke-width=\"").Append(strokeWidth).Append("\"/>");
                break;

            case "custom-shape":
                AppendCustomShapeGeometry(shape, width, height, fill, stroke, strokeWidth, sb);
                break;

            default:
                {
                    double? cornerRadius = ParsePositiveLengthToPoints(shape.GetAttribute("corner-radius", OdfNamespaces.Draw));
                    sb.Append("<rect x=\"0\" y=\"0\" width=\"").Append(wStr).Append("\" height=\"").Append(hStr).Append('"');
                    if (cornerRadius is double radius)
                    {
                        string rStr = FormatSvgNumber(radius);
                        sb.Append(" rx=\"").Append(rStr).Append("\" ry=\"").Append(rStr).Append('"');
                    }

                    sb.Append(" fill=\"").Append(fill)
                        .Append("\" stroke=\"").Append(stroke)
                        .Append("\" stroke-width=\"").Append(strokeWidth).Append("\"/>");
                    break;
                }
        }

        AppendShapeTextLabel(shape, sb);
        sb.Append("</svg>");
        return true;
    }

    private static void AppendCustomShapeGeometry(
        OdfNode shape,
        double width,
        double height,
        string fill,
        string stroke,
        string strokeWidth,
        StringBuilder sb)
    {
        OdfNode? geometry = FindDrawChild(shape, "enhanced-geometry");
        string? shapeType = geometry?.GetAttribute("type", OdfNamespaces.Draw);
        switch (shapeType)
        {
            case "ellipse":
                sb.Append("<ellipse cx=\"").Append(FormatSvgNumber(width / 2.0))
                    .Append("\" cy=\"").Append(FormatSvgNumber(height / 2.0))
                    .Append("\" rx=\"").Append(FormatSvgNumber(width / 2.0))
                    .Append("\" ry=\"").Append(FormatSvgNumber(height / 2.0))
                    .Append("\" fill=\"").Append(fill)
                    .Append("\" stroke=\"").Append(stroke)
                    .Append("\" stroke-width=\"").Append(strokeWidth).Append("\"/>");
                break;
            case "diamond":
                sb.Append("<polygon points=\"")
                    .Append(FormatSvgNumber(width / 2.0)).Append(",0 ")
                    .Append(FormatSvgNumber(width)).Append(',').Append(FormatSvgNumber(height / 2.0)).Append(' ')
                    .Append(FormatSvgNumber(width / 2.0)).Append(',').Append(FormatSvgNumber(height)).Append(" 0,")
                    .Append(FormatSvgNumber(height / 2.0))
                    .Append("\" fill=\"").Append(fill)
                    .Append("\" stroke=\"").Append(stroke)
                    .Append("\" stroke-width=\"").Append(strokeWidth).Append("\"/>");
                break;
            case "round-rectangle":
                sb.Append("<rect x=\"0\" y=\"0\" width=\"").Append(FormatSvgNumber(width))
                    .Append("\" height=\"").Append(FormatSvgNumber(height))
                    .Append("\" rx=\"6\" ry=\"6\" fill=\"").Append(fill)
                    .Append("\" stroke=\"").Append(stroke)
                    .Append("\" stroke-width=\"").Append(strokeWidth).Append("\"/>");
                break;
            default:
                sb.Append("<rect x=\"0\" y=\"0\" width=\"").Append(FormatSvgNumber(width))
                    .Append("\" height=\"").Append(FormatSvgNumber(height))
                    .Append("\" fill=\"").Append(fill)
                    .Append("\" stroke=\"").Append(stroke)
                    .Append("\" stroke-width=\"").Append(strokeWidth).Append("\"/>");
                break;
        }
    }

    private static void AppendShapeTextLabel(OdfNode shape, StringBuilder sb)
    {
        string label = CollectShapeLabel(shape);
        if (label.Length == 0)
        {
            return;
        }

        sb.Append("<text x=\"50%\" y=\"50%\" dominant-baseline=\"middle\" text-anchor=\"middle\" font-size=\"10\" fill=\"#111827\">")
            .Append(WebUtility.HtmlEncode(label))
            .Append("</text>");
    }

    private static string CollectShapeLabel(OdfNode shape)
    {
        var sb = new StringBuilder();
        foreach (OdfNode child in shape.Children)
        {
            if (child.NodeType != OdfNodeType.Element || child.NamespaceUri != OdfNamespaces.Text)
            {
                continue;
            }

            if (child.LocalName is "p" or "h")
            {
                string text = (child.TextContent ?? string.Empty).Trim();
                if (text.Length > 0)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append(' ');
                    }

                    sb.Append(text);
                }
            }
        }

        return sb.ToString();
    }

    private static (string Fill, string Stroke, string StrokeWidth) ResolveShapePresentation(TextDocument document, OdfNode shape)
    {
        string fill = "none";
        string stroke = "#334155";
        string strokeWidth = "1";

        string? styleName = shape.GetAttribute("style-name", OdfNamespaces.Draw);
        if (string.IsNullOrWhiteSpace(styleName))
        {
            return (fill, stroke, strokeWidth);
        }

        string? fillMode = document.StyleEngine.GetStyleProperty(styleName!, "fill", OdfNamespaces.Draw, "graphic");
        if (!string.Equals(fillMode, "none", StringComparison.OrdinalIgnoreCase))
        {
            string? fillColor = document.StyleEngine.GetStyleProperty(styleName!, "fill-color", OdfNamespaces.Draw, "graphic");
            string? sanitizedFill = SanitizeSvgColor(fillColor);
            if (sanitizedFill is not null)
            {
                fill = sanitizedFill;
            }
            else if (string.Equals(fillMode, "solid", StringComparison.OrdinalIgnoreCase))
            {
                fill = "#e2e8f0";
            }
        }

        string? strokeMode = document.StyleEngine.GetStyleProperty(styleName!, "stroke", OdfNamespaces.Draw, "graphic");
        if (string.Equals(strokeMode, "none", StringComparison.OrdinalIgnoreCase))
        {
            stroke = "none";
        }
        else
        {
            string? strokeColor = document.StyleEngine.GetStyleProperty(styleName!, "stroke-color", OdfNamespaces.Svg, "graphic");
            stroke = SanitizeSvgColor(strokeColor) ?? stroke;
        }

        double? widthPts = ParsePositiveLengthToPoints(document.StyleEngine.GetStyleProperty(styleName!, "stroke-width", OdfNamespaces.Svg, "graphic"));
        if (widthPts is double sw)
        {
            strokeWidth = FormatSvgNumber(sw);
        }

        return (fill, stroke, strokeWidth);
    }

    private static string? SanitizeSvgColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value!.Trim();
        if (trimmed[0] == '#')
        {
            if (trimmed.Length is not (4 or 7))
            {
                return null;
            }

            for (int index = 1; index < trimmed.Length; index++)
            {
                char ch = trimmed[index];
                bool isHex = ch is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');
                if (!isHex)
                {
                    return null;
                }
            }

            return trimmed;
        }

        if (trimmed.Length <= 24)
        {
            foreach (char ch in trimmed)
            {
                if (ch is not ((>= 'a' and <= 'z') or (>= 'A' and <= 'Z')))
                {
                    return null;
                }
            }

            return trimmed;
        }

        return null;
    }

    private static double? ParsePositiveLengthToPoints(string? value)
    {
        double? pts = ParseLengthToPoints(value);
        return pts is double result && result > 0 ? result : null;
    }

    private static double? ParseLengthToPoints(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string text = value!.Trim();
        double factor;
        int unitLength;
        if (text.EndsWith("cm", StringComparison.OrdinalIgnoreCase))
        {
            factor = 72.0 / 2.54;
            unitLength = 2;
        }
        else if (text.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
        {
            factor = 72.0 / 25.4;
            unitLength = 2;
        }
        else if (text.EndsWith("in", StringComparison.OrdinalIgnoreCase))
        {
            factor = 72.0;
            unitLength = 2;
        }
        else if (text.EndsWith("pt", StringComparison.OrdinalIgnoreCase))
        {
            factor = 1.0;
            unitLength = 2;
        }
        else if (text.EndsWith("pc", StringComparison.OrdinalIgnoreCase))
        {
            factor = 12.0;
            unitLength = 2;
        }
        else if (text.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            factor = 0.75;
            unitLength = 2;
        }
        else
        {
            factor = 1.0;
            unitLength = 0;
        }

        string numeric = unitLength == 0 ? text : text.Substring(0, text.Length - unitLength);
        return double.TryParse(numeric, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            ? number * factor
            : null;
    }

    private static string FormatSvgNumber(double value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);

    // ---------- 嵌入式圖表（chart:chart） ----------

    private static readonly string[] s_chartPalette =
    [
        "#2563eb",
        "#16a34a",
        "#ea580c",
        "#9333ea",
        "#0891b2",
        "#dc2626",
    ];

    private sealed class ChartSnapshot(
        string kind,
        string? title,
        IReadOnlyList<string> categories,
        IReadOnlyList<(string Name, double[] Values)> series)
    {
        internal string Kind { get; } = kind;

        internal string? Title { get; } = title;

        internal IReadOnlyList<string> Categories { get; } = categories;

        internal IReadOnlyList<(string Name, double[] Values)> Series { get; } = series;
    }

    private static bool TryAppendChart(TextDocument document, OdfNode frame, StringBuilder sb, bool wrapFigure)
    {
        ChartSnapshot? snapshot = TryReadChartSnapshot(document, frame);
        if (snapshot is null)
        {
            return false;
        }

        double width = ClampDouble(ParsePositiveLengthToPoints(frame.GetAttribute("width", OdfNamespaces.Svg)) ?? 320.0, 120.0, 640.0);
        double height = ClampDouble(ParsePositiveLengthToPoints(frame.GetAttribute("height", OdfNamespaces.Svg)) ?? 200.0, 90.0, 480.0);
        string wStr = FormatSvgNumber(width);
        string hStr = FormatSvgNumber(height);

        if (wrapFigure)
        {
            sb.Append("<figure class=\"odf-chart\">");
        }

        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"odf-chart-svg\" role=\"img\" width=\"")
            .Append(wStr).Append("pt\" height=\"").Append(hStr)
            .Append("pt\" viewBox=\"0 0 ").Append(wStr).Append(' ').Append(hStr).Append("\">");

        double topPad = 12.0;
        if (!string.IsNullOrEmpty(snapshot.Title))
        {
            sb.Append("<text class=\"odf-chart-title\" x=\"").Append(FormatSvgNumber(width / 2.0))
                .Append("\" y=\"18\" text-anchor=\"middle\" font-size=\"11\" font-weight=\"bold\" fill=\"#0f172a\">")
                .Append(WebUtility.HtmlEncode(snapshot.Title))
                .Append("</text>");
            topPad = 28.0;
        }

        if (snapshot.Kind is "pie" or "ring")
        {
            RenderPieOrRingSvg(snapshot, width, height, topPad, sb);
        }
        else
        {
            RenderCartesianSvg(snapshot, width, height, topPad, sb);
        }

        sb.Append("</svg>");
        if (wrapFigure)
        {
            sb.Append("</figure>");
        }

        return true;
    }

    private static void RenderCartesianSvg(ChartSnapshot snapshot, double width, double height, double topPad, StringBuilder sb)
    {
        double plotLeft = 36.0;
        double plotRight = width - 16.0;
        double plotTop = topPad + 6.0;
        double legendSpace = snapshot.Series.Count > 0 ? 22.0 : 0.0;
        double plotBottom = height - 22.0 - legendSpace;
        double plotWidth = Math.Max(20.0, plotRight - plotLeft);
        double plotHeight = Math.Max(20.0, plotBottom - plotTop);

        double minVal = 0.0;
        double maxVal = 0.0;
        bool hasAny = false;
        foreach ((_, double[] values) in snapshot.Series)
        {
            foreach (double v in values)
            {
                if (!hasAny)
                {
                    minVal = Math.Min(0.0, v);
                    maxVal = Math.Max(0.0, v);
                    hasAny = true;
                }
                else
                {
                    minVal = Math.Min(minVal, v);
                    maxVal = Math.Max(maxVal, v);
                }
            }
        }

        if (!hasAny || maxVal - minVal < 1e-9)
        {
            maxVal = minVal + 1.0;
        }

        double MapY(double v) => plotBottom - ((v - minVal) / (maxVal - minVal) * plotHeight);
        double zeroY = MapY(0.0);

        sb.Append("<line x1=\"").Append(FormatSvgNumber(plotLeft)).Append("\" y1=\"").Append(FormatSvgNumber(plotTop))
            .Append("\" x2=\"").Append(FormatSvgNumber(plotLeft)).Append("\" y2=\"").Append(FormatSvgNumber(plotBottom))
            .Append("\" stroke=\"#64748b\" stroke-width=\"1\"/>");
        sb.Append("<line x1=\"").Append(FormatSvgNumber(plotLeft)).Append("\" y1=\"").Append(FormatSvgNumber(zeroY))
            .Append("\" x2=\"").Append(FormatSvgNumber(plotRight)).Append("\" y2=\"").Append(FormatSvgNumber(zeroY))
            .Append("\" stroke=\"#64748b\" stroke-width=\"1\"/>");

        sb.Append("<text x=\"").Append(FormatSvgNumber(plotLeft - 4.0)).Append("\" y=\"").Append(FormatSvgNumber(plotTop + 4.0))
            .Append("\" text-anchor=\"end\" font-size=\"8\" fill=\"#475569\">")
            .Append(FormatSvgNumber(maxVal)).Append("</text>");
        sb.Append("<text x=\"").Append(FormatSvgNumber(plotLeft - 4.0)).Append("\" y=\"").Append(FormatSvgNumber(zeroY + 3.0))
            .Append("\" text-anchor=\"end\" font-size=\"8\" fill=\"#475569\">0</text>");

        int catCount = snapshot.Categories.Count;
        int seriesCount = snapshot.Series.Count;
        if (catCount > 0 && seriesCount > 0)
        {
            double groupWidth = plotWidth / catCount;
            if (snapshot.Kind is "line" or "area")
            {
                for (int s = 0; s < seriesCount; s++)
                {
                    string color = s_chartPalette[s % s_chartPalette.Length];
                    double[] values = snapshot.Series[s].Values;
                    var points = new StringBuilder();
                    double firstX = 0;
                    double lastX = 0;
                    for (int c = 0; c < catCount && c < values.Length; c++)
                    {
                        double x = plotLeft + ((c + 0.5) * groupWidth);
                        double y = MapY(values[c]);
                        if (c == 0)
                        {
                            firstX = x;
                        }

                        lastX = x;
                        if (points.Length > 0)
                        {
                            points.Append(' ');
                        }

                        points.Append(FormatSvgNumber(x)).Append(',').Append(FormatSvgNumber(y));
                    }

                    if (snapshot.Kind == "area" && points.Length > 0)
                    {
                        sb.Append("<polygon fill=\"").Append(color).Append("\" fill-opacity=\"0.22\" points=\"")
                            .Append(FormatSvgNumber(firstX)).Append(',').Append(FormatSvgNumber(zeroY)).Append(' ')
                            .Append(points).Append(' ')
                            .Append(FormatSvgNumber(lastX)).Append(',').Append(FormatSvgNumber(zeroY)).Append("\"/>");
                    }

                    sb.Append("<polyline fill=\"none\" stroke=\"").Append(color).Append("\" stroke-width=\"2\" points=\"")
                        .Append(points).Append("\"/>");

                    for (int c = 0; c < catCount && c < values.Length; c++)
                    {
                        double x = plotLeft + ((c + 0.5) * groupWidth);
                        double y = MapY(values[c]);
                        sb.Append("<circle cx=\"").Append(FormatSvgNumber(x)).Append("\" cy=\"").Append(FormatSvgNumber(y))
                            .Append("\" r=\"2.5\" fill=\"").Append(color).Append("\"/>");
                    }
                }
            }
            else
            {
                double innerWidth = groupWidth * 0.72;
                double barWidth = Math.Max(2.0, innerWidth / seriesCount);
                for (int c = 0; c < catCount; c++)
                {
                    double groupStart = plotLeft + (c * groupWidth) + ((groupWidth - innerWidth) / 2.0);
                    for (int s = 0; s < seriesCount; s++)
                    {
                        double[] values = snapshot.Series[s].Values;
                        if (c >= values.Length)
                        {
                            continue;
                        }

                        double yVal = MapY(values[c]);
                        double rectY = Math.Min(yVal, zeroY);
                        double rectH = Math.Max(1.0, Math.Abs(zeroY - yVal));
                        double rectX = groupStart + (s * barWidth);
                        string color = s_chartPalette[s % s_chartPalette.Length];
                        sb.Append("<rect x=\"").Append(FormatSvgNumber(rectX))
                            .Append("\" y=\"").Append(FormatSvgNumber(rectY))
                            .Append("\" width=\"").Append(FormatSvgNumber(Math.Max(1.5, barWidth - 1.0)))
                            .Append("\" height=\"").Append(FormatSvgNumber(rectH))
                            .Append("\" fill=\"").Append(color).Append("\"/>");
                    }
                }
            }

            for (int c = 0; c < catCount; c++)
            {
                double x = plotLeft + ((c + 0.5) * groupWidth);
                sb.Append("<text x=\"").Append(FormatSvgNumber(x)).Append("\" y=\"").Append(FormatSvgNumber(plotBottom + 11.0))
                    .Append("\" text-anchor=\"middle\" font-size=\"8\" fill=\"#334155\">")
                    .Append(WebUtility.HtmlEncode(snapshot.Categories[c]))
                    .Append("</text>");
            }
        }

        if (seriesCount > 0)
        {
            double lx = plotLeft;
            double ly = height - 8.0;
            for (int s = 0; s < seriesCount && lx < width - 20.0; s++)
            {
                string color = s_chartPalette[s % s_chartPalette.Length];
                string label = snapshot.Series[s].Name;
                sb.Append("<rect x=\"").Append(FormatSvgNumber(lx)).Append("\" y=\"").Append(FormatSvgNumber(ly - 7.0))
                    .Append("\" width=\"8\" height=\"8\" fill=\"").Append(color).Append("\"/>");
                sb.Append("<text x=\"").Append(FormatSvgNumber(lx + 11.0)).Append("\" y=\"").Append(FormatSvgNumber(ly))
                    .Append("\" font-size=\"8\" fill=\"#334155\">")
                    .Append(WebUtility.HtmlEncode(label)).Append("</text>");
                lx += 20.0 + (label.Length * 5.2);
            }
        }
    }

    private static void RenderPieOrRingSvg(ChartSnapshot snapshot, double width, double height, double topPad, StringBuilder sb)
    {
        if (snapshot.Series.Count == 0)
        {
            return;
        }

        double[] values = snapshot.Series[0].Values;
        double total = 0.0;
        for (int i = 0; i < values.Length; i++)
        {
            total += Math.Max(0.0, values[i]);
        }

        double availH = Math.Max(30.0, height - topPad - 12.0);
        double radius = Math.Min(width * 0.28, availH * 0.44);
        double cx = Math.Max(radius + 14.0, width * 0.35);
        double cy = topPad + (availH / 2.0);

        if (total > 0)
        {
            double angle = -Math.PI / 2.0;
            for (int i = 0; i < values.Length; i++)
            {
                double val = Math.Max(0.0, values[i]);
                if (val <= 0)
                {
                    continue;
                }

                double sweep = (val / total) * (2.0 * Math.PI);
                string color = s_chartPalette[i % s_chartPalette.Length];
                if (sweep >= (2.0 * Math.PI) - 1e-4)
                {
                    sb.Append("<circle cx=\"").Append(FormatSvgNumber(cx)).Append("\" cy=\"").Append(FormatSvgNumber(cy))
                        .Append("\" r=\"").Append(FormatSvgNumber(radius)).Append("\" fill=\"").Append(color)
                        .Append("\" stroke=\"#ffffff\" stroke-width=\"1\"/>");
                }
                else
                {
                    double x1 = cx + (radius * Math.Cos(angle));
                    double y1 = cy + (radius * Math.Sin(angle));
                    double end = angle + sweep;
                    double x2 = cx + (radius * Math.Cos(end));
                    double y2 = cy + (radius * Math.Sin(end));
                    int largeArc = sweep > Math.PI ? 1 : 0;
                    sb.Append("<path d=\"M ").Append(FormatSvgNumber(cx)).Append(' ').Append(FormatSvgNumber(cy))
                        .Append(" L ").Append(FormatSvgNumber(x1)).Append(' ').Append(FormatSvgNumber(y1))
                        .Append(" A ").Append(FormatSvgNumber(radius)).Append(' ').Append(FormatSvgNumber(radius))
                        .Append(" 0 ").Append(largeArc).Append(" 1 ")
                        .Append(FormatSvgNumber(x2)).Append(' ').Append(FormatSvgNumber(y2))
                        .Append(" Z\" fill=\"").Append(color).Append("\" stroke=\"#ffffff\" stroke-width=\"1\"/>");
                }

                angle += sweep;
            }

            if (snapshot.Kind == "ring")
            {
                sb.Append("<circle cx=\"").Append(FormatSvgNumber(cx)).Append("\" cy=\"").Append(FormatSvgNumber(cy))
                    .Append("\" r=\"").Append(FormatSvgNumber(radius * 0.48)).Append("\" fill=\"#ffffff\"/>");
            }
        }

        double lx = cx + radius + 18.0;
        double ly = topPad + 16.0;
        for (int i = 0; i < snapshot.Categories.Count && ly < height - 6.0; i++)
        {
            string color = s_chartPalette[i % s_chartPalette.Length];
            sb.Append("<rect x=\"").Append(FormatSvgNumber(lx)).Append("\" y=\"").Append(FormatSvgNumber(ly - 7.0))
                .Append("\" width=\"8\" height=\"8\" fill=\"").Append(color).Append("\"/>");
            sb.Append("<text x=\"").Append(FormatSvgNumber(lx + 12.0)).Append("\" y=\"").Append(FormatSvgNumber(ly))
                .Append("\" font-size=\"8\" fill=\"#334155\">")
                .Append(WebUtility.HtmlEncode(snapshot.Categories[i])).Append("</text>");
            ly += 13.0;
        }
    }

    private static ChartSnapshot? TryReadChartSnapshot(TextDocument document, OdfNode frame)
    {
        OdfNode? objNode = FindDrawChild(frame, "object");
        if (objNode is null)
        {
            return null;
        }

        XElement? chartElement = FindInlineChartElement(objNode);
        if (chartElement is null)
        {
            string? href = objNode.GetAttribute("href", OdfNamespaces.XLink);
            string? entryPath = ResolveSafeSubDocumentContentPath(href);
            if (entryPath is null || !document.Package.HasEntry(entryPath))
            {
                return null;
            }

            try
            {
                using Stream stream = document.Package.GetEntryStream(entryPath);
                var settings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = 10_000_000,
                    MaxCharactersFromEntities = 1024,
                };
                using XmlReader reader = XmlReader.Create(stream, settings);
                XDocument subDoc = XDocument.Load(reader, LoadOptions.None);
                chartElement = subDoc.Descendants(XName.Get("chart", OdfNamespaces.Chart)).FirstOrDefault();
            }
            catch (Exception ex) when (ex is IOException or KeyNotFoundException or InvalidOperationException or XmlException or ArgumentException)
            {
                return null;
            }
        }

        return chartElement is null ? null : ParseChartSnapshot(chartElement);
    }

    private static XElement? FindInlineChartElement(OdfNode objectNode)
    {
        OdfNode? chartNode = FindFirstElement(objectNode, OdfNamespaces.Chart, "chart", 0);
        return chartNode is null ? null : ConvertOdfNodeToXElement(chartNode, 0);
    }

    private static OdfNode? FindFirstElement(OdfNode node, string namespaceUri, string localName, int depth)
    {
        if (depth > 32)
        {
            return null;
        }

        foreach (OdfNode child in node.Children)
        {
            if (child.NodeType != OdfNodeType.Element)
            {
                continue;
            }

            if (child.NamespaceUri == namespaceUri && child.LocalName == localName)
            {
                return child;
            }

            OdfNode? found = FindFirstElement(child, namespaceUri, localName, depth + 1);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static XElement ConvertOdfNodeToXElement(OdfNode node, int depth)
    {
        XName name = string.IsNullOrEmpty(node.NamespaceUri)
            ? XName.Get(node.LocalName)
            : XName.Get(node.LocalName, node.NamespaceUri);
        var element = new XElement(name);
        foreach (KeyValuePair<OdfAttributeName, string> attr in node.Attributes)
        {
            XName attrName = string.IsNullOrEmpty(attr.Key.NamespaceUri)
                ? XName.Get(attr.Key.LocalName)
                : XName.Get(attr.Key.LocalName, attr.Key.NamespaceUri);
            element.SetAttributeValue(attrName, attr.Value);
        }

        if (depth < 64)
        {
            foreach (OdfNode child in node.Children)
            {
                if (child.NodeType == OdfNodeType.Element)
                {
                    element.Add(ConvertOdfNodeToXElement(child, depth + 1));
                }
                else if (child.NodeType == OdfNodeType.Text && !string.IsNullOrEmpty(child.TextContent))
                {
                    element.Add(child.TextContent);
                }
            }
        }

        return element;
    }

    private static string? ResolveSafeSubDocumentContentPath(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return null;
        }

        string normalized = href!.Trim().Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized.Substring(2);
        }

        normalized = normalized.Trim('/');
#if NETSTANDARD2_0
        if (normalized.Length == 0 || normalized.IndexOf(':') >= 0)
#else
        if (normalized.Length == 0 || normalized.Contains(':'))
#endif
        {
            return null;
        }

        string[] segments = normalized.Split('/');
        foreach (string seg in segments)
        {
            if (seg.Length == 0 || seg is "." or "..")
            {
                return null;
            }
        }

        return normalized + "/content.xml";
    }

    private static ChartSnapshot ParseChartSnapshot(XElement chart)
    {
        string? chartClass = (string?)chart.Attribute(XName.Get("class", OdfNamespaces.Chart));
        string kind = chartClass switch
        {
            "chart:line" or "line" => "line",
            "chart:area" or "area" => "area",
            "chart:circle" or "circle" or "chart:pie" or "pie" => "pie",
            "chart:ring" or "ring" => "ring",
            _ => "bar",
        };

        XElement? titleEl = chart.Element(XName.Get("title", OdfNamespaces.Chart));
        string? title = titleEl is null
            ? null
            : string.Join(" ", titleEl.Descendants(XName.Get("p", OdfNamespaces.Text))
                .Select(p => p.Value.Trim())
                .Where(text => text.Length > 0));
        if (string.IsNullOrWhiteSpace(title))
        {
            title = null;
        }

        var categories = new List<string>();
        var seriesList = new List<(string Name, double[] Values)>();
        XElement? table = chart.Descendants(XName.Get("table", OdfNamespaces.Table)).FirstOrDefault();
        if (table is not null)
        {
            ParseChartTableData(table, categories, seriesList);
        }

        return new ChartSnapshot(kind, title, categories, seriesList);
    }

    private static void ParseChartTableData(
        XElement table,
        List<string> categories,
        List<(string Name, double[] Values)> seriesList)
    {
        XName headerRowsName = XName.Get("table-header-rows", OdfNamespaces.Table);
        XName rowsGroupName = XName.Get("table-rows", OdfNamespaces.Table);
        XName rowName = XName.Get("table-row", OdfNamespaces.Table);

        var headerRows = new List<List<(bool IsNumeric, double Number, string Text)>>();
        var bodyRows = new List<List<(bool IsNumeric, double Number, string Text)>>();

        foreach (XElement child in table.Elements())
        {
            if (child.Name == headerRowsName)
            {
                foreach (XElement r in child.Elements(rowName))
                {
                    if (headerRows.Count < 4)
                    {
                        headerRows.Add(ReadChartTableRow(r));
                    }
                }
            }
            else if (child.Name == rowsGroupName)
            {
                foreach (XElement r in child.Elements(rowName))
                {
                    if (bodyRows.Count < 100)
                    {
                        bodyRows.Add(ReadChartTableRow(r));
                    }
                }
            }
            else if (child.Name == rowName && bodyRows.Count < 100)
            {
                bodyRows.Add(ReadChartTableRow(child));
            }
        }

        if (headerRows.Count == 0 && bodyRows.Count >= 2 && bodyRows[0].Count >= 2 &&
            bodyRows[0].Skip(1).Any(cell => !cell.IsNumeric && !string.IsNullOrEmpty(cell.Text)))
        {
            headerRows.Add(bodyRows[0]);
            bodyRows.RemoveAt(0);
        }

        int maxCols = bodyRows.Count == 0 ? 0 : bodyRows.Max(r => r.Count);
        if (maxCols == 0)
        {
            return;
        }

        int valueStartCol = maxCols >= 2 ? 1 : 0;
        int seriesCount = Math.Min(16, maxCols - valueStartCol);
        List<(bool IsNumeric, double Number, string Text)>? header = headerRows.Count > 0 ? headerRows[headerRows.Count - 1] : null;
        string[] seriesNames = new string[seriesCount];
        double[][] seriesValues = new double[seriesCount][];
        for (int s = 0; s < seriesCount; s++)
        {
            int col = valueStartCol + s;
            string? headerText = header is not null && col < header.Count ? header[col].Text : null;
            seriesNames[s] = string.IsNullOrWhiteSpace(headerText)
                ? "Series " + (s + 1).ToString(CultureInfo.InvariantCulture)
                : headerText!;
            seriesValues[s] = new double[bodyRows.Count];
        }

        for (int r = 0; r < bodyRows.Count; r++)
        {
            List<(bool IsNumeric, double Number, string Text)> row = bodyRows[r];
            string category = valueStartCol == 1 && row.Count > 0 && !string.IsNullOrWhiteSpace(row[0].Text)
                ? row[0].Text
                : (r + 1).ToString(CultureInfo.InvariantCulture);
            categories.Add(category);

            for (int s = 0; s < seriesCount; s++)
            {
                int col = valueStartCol + s;
                seriesValues[s][r] = col < row.Count && row[col].IsNumeric ? row[col].Number : 0.0;
            }
        }

        for (int s = 0; s < seriesCount; s++)
        {
            seriesList.Add((seriesNames[s], seriesValues[s]));
        }
    }

    private static List<(bool IsNumeric, double Number, string Text)> ReadChartTableRow(XElement row)
    {
        var cells = new List<(bool, double, string)>();
        XName cellName = XName.Get("table-cell", OdfNamespaces.Table);
        XName coveredName = XName.Get("covered-table-cell", OdfNamespaces.Table);
        XName repeatName = XName.Get("number-columns-repeated", OdfNamespaces.Table);
        XName valueTypeName = XName.Get("value-type", OdfNamespaces.Office);
        XName valueAttrName = XName.Get("value", OdfNamespaces.Office);

        foreach (XElement cell in row.Elements())
        {
            if (cell.Name != cellName && cell.Name != coveredName)
            {
                continue;
            }

            int repeat = int.TryParse((string?)cell.Attribute(repeatName), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) && r > 0
                ? Math.Min(r, 32)
                : 1;
            string? valueType = (string?)cell.Attribute(valueTypeName);
            string text = cell.Value.Trim();
            bool isNumeric = false;
            double number = 0.0;

            if (valueType is "float" or "currency" or "percentage")
            {
                string? rawVal = (string?)cell.Attribute(valueAttrName);
                if (double.TryParse(rawVal ?? text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                {
                    isNumeric = true;
                    number = parsed;
                    if (text.Length == 0)
                    {
                        text = parsed.ToString("0.##", CultureInfo.InvariantCulture);
                    }
                }
            }
            else if (string.IsNullOrEmpty(valueType) &&
                double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedText))
            {
                isNumeric = true;
                number = parsedText;
            }

            for (int i = 0; i < repeat && cells.Count < 32; i++)
            {
                cells.Add((isNumeric, number, text));
            }
        }

        return cells;
    }

    private static double ClampDouble(double value, double min, double max) =>
        value < min ? min : (value > max ? max : value);

    private static void AppendEncodedText(StringBuilder sb, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        sb.Append(WebUtility.HtmlEncode(text));
    }
}
