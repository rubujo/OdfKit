using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OdfKit.Export.PdfInternal;

/// <summary>
/// 把段落與表格排版成多頁：貪婪斷行（含中日韓禁則）、對齊、清單縮排、表格列分頁與標題列重複。
/// Lays paragraphs and tables out into pages: greedy line breaking (with CJK line-break rules), alignment,
/// hanging indents, table row pagination and repeated header rows.
/// </summary>
internal sealed class PdfLayoutEngine
{
    internal const double PointsPerCentimeter = 72.0 / 2.54;
    private const double TabStop = 36;
    private const double CellPaddingX = 3;
    private const double CellPaddingY = 2;

    private readonly PdfFontProvider _fonts;
    private readonly PdfFontResource _defaultFont;
    private readonly PdfImageTable _images;
    private readonly List<PdfPageBuilder> _pages = [];
    private readonly double _pageWidth;
    private readonly double _pageHeight;
    private readonly double _margin;
    private PdfPageBuilder _page;
    private double _y;

    internal PdfLayoutEngine(PdfFontProvider fonts, string defaultFontName, PdfImageTable images, double pageWidth, double pageHeight, double margin)
    {
        _fonts = fonts;
        _defaultFont = fonts.GetRequired(defaultFontName);
        _images = images;
        _pageWidth = pageWidth;
        _pageHeight = pageHeight;
        _margin = margin;
        _page = NewPageCore();
    }

    internal IReadOnlyList<PdfPageBuilder> Pages => _pages;

    internal double ContentWidth => _pageWidth - (2 * _margin);

    private double Top => _margin;

    private double Bottom => _pageHeight - _margin;

    private PdfPageBuilder NewPageCore()
    {
        var page = new PdfPageBuilder(_pageWidth, _pageHeight);
        _pages.Add(page);
        _y = Top;
        return page;
    }

    private void NewPage() => _page = NewPageCore();

    // ---------- 內容流 ----------

    internal void Layout(PdfContent content)
    {
        for (int index = 0; index < content.Blocks.Count; index++)
        {
            object block = content.Blocks[index];
            if (block is ParagraphBlock paragraph)
            {
                // 標題與其後第一個內容單位一起換頁，避免標題孤立在頁底。
                double keep = 0;
                if (paragraph.KeepWithNext && index + 1 < content.Blocks.Count)
                {
                    keep = content.Blocks[index + 1] switch
                    {
                        TableBlock => 70,
                        ParagraphBlock next => FirstLineHeight(next),
                        _ => 0,
                    };
                }

                FlowParagraph(paragraph, _margin, ContentWidth, keep);
            }
            else if (block is TableBlock table)
            {
                FlowTable(table);
            }
        }
    }

    private double FirstLineHeight(ParagraphBlock paragraph)
    {
        List<LineBox> lines = BreakLines(paragraph, ContentWidth);
        return lines.Count > 0 ? lines[0].Height + paragraph.SpaceBefore : 0;
    }

    private void FlowParagraph(ParagraphBlock paragraph, double originX, double width, double keepWithNextHeight)
    {
        List<LineBox> lines = BreakLines(paragraph, width);
        double before = _y > Top ? paragraph.SpaceBefore : 0;
        if (paragraph.KeepWithNext && lines.Count > 0 && _y + before + lines[0].Height + paragraph.SpaceAfter + keepWithNextHeight > Bottom && _y > Top)
        {
            NewPage();
            before = 0;
        }

        _y += before;
        foreach (LineBox line in lines)
        {
            if (_y + line.Height > Bottom && _y > Top)
            {
                NewPage();
            }

            DrawLine(_page, line, originX, _y);
            _y += line.Height;
        }

        _y += paragraph.SpaceAfter;
    }

    // ---------- 斷行 ----------

    private enum AtomKind
    {
        Glyph,
        Space,
        Tab,
        Break,
        Image,
        Shape,
        Chart,
    }

    private sealed class Atom
    {
        internal AtomKind Kind;
        internal int CodePoint;
        internal PdfFontResource? Font;
        internal int Glyph;
        internal double Width;
        internal RunStyle Style = null!;
        internal bool Preserve;
        internal ImageInline? Image;
        internal ShapeInline? Shape;
        internal ChartInline? Chart;
        internal (string? Author, string Contents)? TextAnnotation;
    }

    private sealed class Fragment
    {
        internal PdfFontResource? Font;
        internal RunStyle Style = null!;
        internal double X;
        internal double Width;
        internal List<(int Glyph, int CodePoint)> Glyphs = [];
        internal ImageInline? Image;
        internal ShapeInline? Shape;
        internal ChartInline? Chart;
        internal (string? Author, string Contents)? TextAnnotation;
    }

    private sealed class LineBox
    {
        internal List<Fragment> Fragments = [];
        internal double Height;
        internal double Ascent;
    }

    private List<Atom> BuildAtoms(ParagraphBlock paragraph)
    {
        var atoms = new List<Atom>();
        foreach (PdfInline inline in paragraph.Inlines)
        {
            switch (inline)
            {
                case TextInline text:
                    AppendText(atoms, text);
                    break;
                case TabInline tab:
                    atoms.Add(new Atom { Kind = AtomKind.Tab, Style = tab.Style });
                    break;
                case BreakInline lineBreak:
                    atoms.Add(new Atom { Kind = AtomKind.Break, Style = lineBreak.Style });
                    break;
                case ImageInline image:
                    atoms.Add(new Atom
                    {
                        Kind = AtomKind.Image,
                        Image = image,
                        Width = image.Width,
                        Style = paragraph.BaseStyle,
                    });
                    break;
                case ShapeInline shape:
                    atoms.Add(new Atom
                    {
                        Kind = AtomKind.Shape,
                        Shape = shape,
                        Width = shape.Width,
                        Style = paragraph.BaseStyle,
                    });
                    break;
                case ChartInline chart:
                    atoms.Add(new Atom
                    {
                        Kind = AtomKind.Chart,
                        Chart = chart,
                        Width = chart.Width,
                        Style = paragraph.BaseStyle,
                    });
                    break;
                case TextAnnotationInline annot:
                    {
                        int before = atoms.Count;
                        AppendText(atoms, new TextInline(annot.Marker, annot.Style, true));
                        if (atoms.Count > before)
                        {
                            atoms[before].TextAnnotation = (annot.Author, annot.Contents);
                        }

                        break;
                    }
            }
        }

        return atoms;
    }

    private void AppendText(List<Atom> atoms, TextInline text)
    {
        PdfFontResource primary = (text.Style.FontName is null ? null : _fonts.TryGet(text.Style.FontName)) ?? _defaultFont;
        string value = text.Text;
        for (int index = 0; index < value.Length; index++)
        {
            int codePoint = value[index];
            if (char.IsHighSurrogate(value[index]) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
            {
                codePoint = char.ConvertToUtf32(value[index], value[index + 1]);
                index++;
            }

            if (codePoint == ' ' || codePoint == '\t' || codePoint == '\n' || codePoint == '\r')
            {
                bool collapsible = !text.Preserve;
                if (collapsible && atoms.Count > 0 && atoms[atoms.Count - 1].Kind == AtomKind.Space && !atoms[atoms.Count - 1].Preserve)
                {
                    continue;
                }

                AddGlyph(atoms, primary, ' ', text.Style, AtomKind.Space, text.Preserve);
                continue;
            }

            if (codePoint < 0x20 || codePoint == 0x7F || (codePoint >= 0x200B && codePoint <= 0x200F) || codePoint == 0xFEFF)
            {
                continue;
            }

            AddGlyph(atoms, primary, codePoint, text.Style, AtomKind.Glyph, false);
        }
    }

    private void AddGlyph(List<Atom> atoms, PdfFontResource primary, int codePoint, RunStyle style, AtomKind kind, bool preserve)
    {
        (PdfFontResource font, int glyph) = _fonts.Resolve(primary, codePoint);
        double advance = font.Font.GetAdvance(glyph) * style.Size / font.Font.UnitsPerEm;
        atoms.Add(new Atom
        {
            Kind = kind,
            CodePoint = codePoint,
            Font = font,
            Glyph = glyph,
            Width = advance,
            Style = style,
            Preserve = preserve,
        });
    }

    private static bool IsCjk(int cp) =>
        (cp >= 0x2E80 && cp <= 0x9FFF) || (cp >= 0xAC00 && cp <= 0xD7AF) || (cp >= 0xF900 && cp <= 0xFAFF)
        || (cp >= 0xFE30 && cp <= 0xFE4F) || (cp >= 0xFF00 && cp <= 0xFFEF) || (cp >= 0x1100 && cp <= 0x11FF)
        || (cp >= 0x1B000 && cp <= 0x1B16F) || (cp >= 0x20000 && cp <= 0x3FFFF);

    private static readonly HashSet<int> NoBreakBeforeSet = BuildSet("，。、．：；！？）］｝〕〉》」』】〙〗〟’”ー…‥ぁぃぅぇぉっゃゅょゎァィゥェォッャュョヮ々!?,.;:)]}%");

    private static readonly HashSet<int> NoBreakAfterSet = BuildSet("（［｛〔〈《「『【〘〖〝‘“([{");

    private static HashSet<int> BuildSet(string characters)
    {
        var set = new HashSet<int>();
        foreach (char c in characters)
        {
            set.Add(c);
        }

        return set;
    }

    private static bool NoBreakBefore(int cp) => NoBreakBeforeSet.Contains(cp);

    private static bool NoBreakAfter(int cp) => NoBreakAfterSet.Contains(cp);

    private static bool CanBreakBetween(Atom a, Atom b)
    {
        if (a.Kind == AtomKind.Space || a.Kind == AtomKind.Tab)
        {
            return true;
        }

        if (a.Kind == AtomKind.Image || b.Kind == AtomKind.Image || a.Kind == AtomKind.Shape || b.Kind == AtomKind.Shape || a.Kind == AtomKind.Chart || b.Kind == AtomKind.Chart)
        {
            return true;
        }

        if (b.Kind != AtomKind.Glyph)
        {
            return false;
        }

        if (IsCjk(a.CodePoint) || IsCjk(b.CodePoint))
        {
            return !NoBreakBefore(b.CodePoint) && !NoBreakAfter(a.CodePoint);
        }

        return (a.CodePoint == '-' || (a.CodePoint >= 0x2010 && a.CodePoint <= 0x2014)) && char.IsLetterOrDigit((char)Math.Min(b.CodePoint, 0xFFFF));
    }

    private List<LineBox> BreakLines(ParagraphBlock paragraph, double contentWidth)
    {
        List<Atom> atoms = BuildAtoms(paragraph);
        var lines = new List<LineBox>();
        double firstStart = Math.Max(0, paragraph.LeftIndent + paragraph.FirstLineIndent);
        double restStart = Math.Max(0, paragraph.LeftIndent);
        double firstWidth = Math.Max(20, contentWidth - firstStart);
        double restWidth = Math.Max(20, contentWidth - restStart);

        if (atoms.Count == 0)
        {
            lines.Add(BuildLine(atoms, 0, -1, firstStart, firstWidth, paragraph, isLast: true, forced: false));
            return lines;
        }

        int index = 0;
        bool first = true;
        while (index < atoms.Count)
        {
            double start = first ? firstStart : restStart;
            double width = first ? firstWidth : restWidth;
            while (index < atoms.Count && atoms[index].Kind == AtomKind.Space && !atoms[index].Preserve)
            {
                index++;
            }

            if (index >= atoms.Count)
            {
                break;
            }

            double used = 0;
            int lastBreak = -1;
            int i = index;
            bool forced = false;
            while (i < atoms.Count)
            {
                Atom atom = atoms[i];
                if (atom.Kind == AtomKind.Break)
                {
                    forced = true;
                    break;
                }

                if (atom.Kind == AtomKind.Tab)
                {
                    double position = start + used;
                    double next = (Math.Floor((position + 0.5) / TabStop) + 1) * TabStop;
                    atom.Width = Math.Max(1, next - position);
                }

                double newUsed = used + atom.Width;
                if (atom.Kind != AtomKind.Space && newUsed > width + 0.01 && i > index)
                {
                    break;
                }

                used = newUsed;
                if (i + 1 < atoms.Count && CanBreakBetween(atom, atoms[i + 1]))
                {
                    lastBreak = i;
                }

                i++;
            }

            int end;
            int next2;
            if (forced)
            {
                end = i - 1;
                next2 = i + 1;
            }
            else if (i >= atoms.Count)
            {
                end = atoms.Count - 1;
                next2 = atoms.Count;
            }
            else if (lastBreak >= index)
            {
                end = lastBreak;
                next2 = lastBreak + 1;
            }
            else
            {
                end = Math.Max(index, i - 1);
                next2 = end + 1;
            }

            bool isLast = next2 >= atoms.Count && !forced;
            lines.Add(BuildLine(atoms, index, end, start, width, paragraph, isLast, forced));
            index = next2;
            first = false;
            if (forced && index >= atoms.Count)
            {
                // 段落以強制換行結尾時補一個空行。
                lines.Add(BuildLine(atoms, 0, -1, restStart, restWidth, paragraph, isLast: true, forced: false));
            }
        }

        if (lines.Count == 0)
        {
            lines.Add(BuildLine(atoms, 0, -1, firstStart, firstWidth, paragraph, isLast: true, forced: false));
        }

        return lines;
    }

    private LineBox BuildLine(List<Atom> atoms, int start, int end, double lineStart, double width, ParagraphBlock paragraph, bool isLast, bool forced)
    {
        var line = new LineBox();
        // 行尾空白不計入寬度與對齊。
        int visibleEnd = end;
        while (visibleEnd >= start && (atoms[visibleEnd].Kind == AtomKind.Space && !atoms[visibleEnd].Preserve))
        {
            visibleEnd--;
        }

        double contentWidth = 0;
        double ascent = 0;
        double descent = 0;
        for (int i = start; i <= visibleEnd; i++)
        {
            Atom atom = atoms[i];
            contentWidth += atom.Width;
            (double a, double d) = Metrics(atom);
            ascent = Math.Max(ascent, a);
            descent = Math.Max(descent, d);
        }

        if (visibleEnd < start)
        {
            (double a, double d) = BaseMetrics(paragraph.BaseStyle);
            ascent = a;
            descent = d;
        }

        line.Ascent = ascent;
        line.Height = ascent + descent;

        double offset = 0;
        double extraPerGap = 0;
        var gaps = new HashSet<int>();
        double slack = width - contentWidth;
        switch (paragraph.Align)
        {
            case PdfAlign.Center:
                offset = Math.Max(0, slack / 2);
                break;
            case PdfAlign.Right:
                offset = Math.Max(0, slack);
                break;
            case PdfAlign.Justify:
                if (!isLast && !forced && slack > 0.5)
                {
                    bool hasSpace = false;
                    for (int i = start; i < visibleEnd; i++)
                    {
                        if (atoms[i].Kind == AtomKind.Space)
                        {
                            hasSpace = true;
                            gaps.Add(i);
                        }
                    }

                    if (!hasSpace)
                    {
                        for (int i = start; i < visibleEnd; i++)
                        {
                            if (CanBreakBetween(atoms[i], atoms[i + 1]))
                            {
                                gaps.Add(i);
                            }
                        }
                    }

                    if (gaps.Count > 0)
                    {
                        extraPerGap = slack / gaps.Count;
                    }
                }

                break;
        }

        double x = lineStart + offset;
        Fragment? current = null;
        for (int i = start; i <= visibleEnd; i++)
        {
            Atom atom = atoms[i];
            if (atom.Kind == AtomKind.Image && atom.Image is ImageInline image)
            {
                line.Fragments.Add(new Fragment { Style = atom.Style, X = x, Width = atom.Width, Image = image });
                x += atom.Width + (gaps.Contains(i) ? extraPerGap : 0);
                current = null;
                continue;
            }

            if (atom.Kind == AtomKind.Shape && atom.Shape is ShapeInline shape)
            {
                line.Fragments.Add(new Fragment { Style = atom.Style, X = x, Width = atom.Width, Shape = shape });
                x += atom.Width + (gaps.Contains(i) ? extraPerGap : 0);
                current = null;
                continue;
            }

            if (atom.Kind == AtomKind.Chart && atom.Chart is ChartInline chart)
            {
                line.Fragments.Add(new Fragment { Style = atom.Style, X = x, Width = atom.Width, Chart = chart });
                x += atom.Width + (gaps.Contains(i) ? extraPerGap : 0);
                current = null;
                continue;
            }

            if (atom.Kind == AtomKind.Tab || atom.Font is null)
            {
                x += atom.Width;
                current = null;
                continue;
            }

            if (current is null || current.Font != atom.Font || !current.Style.SameAs(atom.Style))
            {
                current = new Fragment { Font = atom.Font, Style = atom.Style, X = x };
                line.Fragments.Add(current);
            }

            current.TextAnnotation ??= atom.TextAnnotation;

            current.Glyphs.Add((atom.Glyph, atom.CodePoint));
            current.Width += atom.Width;
            x += atom.Width;
            if (gaps.Contains(i))
            {
                current.Width += extraPerGap;
                x += extraPerGap;
                current = null;
            }
        }

        return line;
    }

    private (double Ascent, double Descent) Metrics(Atom atom)
    {
        if (atom.Kind == AtomKind.Image && atom.Image is ImageInline image)
        {
            return (image.Height, 0);
        }

        if (atom.Kind == AtomKind.Shape && atom.Shape is ShapeInline shape)
        {
            return (shape.Height, 0);
        }

        if (atom.Kind == AtomKind.Chart && atom.Chart is ChartInline chart)
        {
            return (chart.Height, 0);
        }

        return atom.Font is null ? BaseMetrics(atom.Style) : FontMetrics(atom.Font, atom.Style.Size);
    }

    private (double Ascent, double Descent) BaseMetrics(RunStyle style)
    {
        PdfFontResource font = (style.FontName is null ? null : _fonts.TryGet(style.FontName)) ?? _defaultFont;
        return FontMetrics(font, style.Size);
    }

    private static (double Ascent, double Descent) FontMetrics(PdfFontResource font, double size)
    {
        double scale = size / font.Font.UnitsPerEm;
        double ascent = font.Font.Ascent * scale;
        double descent = -font.Font.Descent * scale;
        double natural = ascent + descent + (font.Font.LineGap * scale);
        double target = Math.Max(natural, size * 1.2);
        double extra = target - ascent - descent;
        if (extra > 0)
        {
            ascent += extra * 0.8;
            descent += extra * 0.2;
        }

        return (ascent, descent);
    }

    // ---------- 繪製 ----------

    private void DrawLine(PdfPageBuilder page, LineBox line, double originX, double top)
    {
        double baseline = top + line.Ascent;
        foreach (Fragment fragment in line.Fragments)
        {
            double x = originX + fragment.X;
            if (fragment.Image is ImageInline image)
            {
                page.Image(image.ResourceName, x, baseline - image.Height, image.Width, image.Height);
                if (image.Link is string imageLink)
                {
                    page.Link(x, baseline - image.Height, x + image.Width, baseline, imageLink);
                }

                continue;
            }

            if (fragment.Shape is ShapeInline shape)
            {
                DrawShape(page, shape, x, baseline - shape.Height);
                continue;
            }

            if (fragment.Chart is ChartInline chart)
            {
                DrawChart(page, chart, x, baseline - chart.Height);
                continue;
            }

            RunStyle style = fragment.Style;
            PdfColor color = style.Color ?? PdfColor.Black;
            page.Text(fragment.Font!, style.Size, x, baseline, fragment.Glyphs, style.Bold, style.Italic, color);
            if (style.Underline)
            {
                double underlineY = baseline + (style.Size * 0.12);
                page.Line(x, underlineY, x + fragment.Width, underlineY, Math.Max(0.4, style.Size * 0.05), color);
            }

            if (style.Link is string link)
            {
                page.Link(x, baseline - (style.Size * 0.9), x + fragment.Width, baseline + (style.Size * 0.25), link);
            }

            if (fragment.TextAnnotation is { } textAnnot)
            {
                page.TextAnnotation(
                    x,
                    baseline - style.Size,
                    Math.Max(12, fragment.Width),
                    Math.Max(12, style.Size * 1.2),
                    textAnnot.Author,
                    textAnnot.Contents);
            }
        }
    }

    private void DrawShape(PdfPageBuilder page, ShapeInline shape, double x, double yTop)
    {
        switch (shape.Kind)
        {
            case PdfShapeKind.Ellipse:
                page.Ellipse(x, yTop, shape.Width, shape.Height, shape.FillColor, shape.StrokeColor, shape.StrokeWidth);
                break;
            case PdfShapeKind.Diamond:
                page.Diamond(x, yTop, shape.Width, shape.Height, shape.FillColor, shape.StrokeColor, shape.StrokeWidth);
                break;
            case PdfShapeKind.Line:
                if (shape.StrokeColor is PdfColor lineColor)
                {
                    page.Line(x + shape.X1, yTop + shape.Y1, x + shape.X2, yTop + shape.Y2, shape.StrokeWidth, lineColor);
                }

                break;
            default:
                page.FilledRectangle(x, yTop, shape.Width, shape.Height, shape.FillColor, shape.StrokeColor, shape.StrokeWidth);
                break;
        }

        if (string.IsNullOrWhiteSpace(shape.Label))
        {
            return;
        }

        DrawLabelText(page, shape.Label!, shape.LabelStyle, x + (shape.Width / 2.0), yTop + (shape.Height / 2.0), centered: true);
    }

    private static readonly PdfColor[] s_chartColors =
    [
        new PdfColor(0.145, 0.388, 0.922),
        new PdfColor(0.086, 0.639, 0.290),
        new PdfColor(0.918, 0.345, 0.047),
        new PdfColor(0.576, 0.200, 0.918),
        new PdfColor(0.031, 0.569, 0.698),
        new PdfColor(0.863, 0.149, 0.149),
    ];

    private static readonly PdfColor[] s_chartSoftAreaColors =
    [
        new PdfColor(0.75, 0.85, 0.98),
        new PdfColor(0.78, 0.93, 0.82),
        new PdfColor(0.98, 0.84, 0.75),
        new PdfColor(0.89, 0.80, 0.98),
        new PdfColor(0.76, 0.92, 0.95),
        new PdfColor(0.98, 0.80, 0.80),
    ];

    private void DrawChart(PdfPageBuilder page, ChartInline chart, double x, double yTop)
    {
        var borderColor = new PdfColor(0.85, 0.88, 0.92);
        page.FilledRectangle(x, yTop, chart.Width, chart.Height, new PdfColor(1, 1, 1), borderColor, 0.6);

        double topPad = 10.0;
        if (!string.IsNullOrWhiteSpace(chart.Title))
        {
            RunStyle titleStyle = new(chart.LabelStyle.FontName, 10.0, true, false, false, PdfColor.Black, null);
            DrawLabelText(page, chart.Title!, titleStyle, x + (chart.Width / 2.0), yTop + 14.0, centered: true);
            topPad = 26.0;
        }

        if (chart.Kind is PdfChartKind.Pie or PdfChartKind.Ring)
        {
            DrawPieOrRingChart(page, chart, x, yTop, topPad);
        }
        else
        {
            DrawCartesianChart(page, chart, x, yTop, topPad);
        }
    }

    private void DrawCartesianChart(PdfPageBuilder page, ChartInline chart, double x, double yTop, double topPad)
    {
        double plotLeft = x + 36.0;
        double plotRight = x + chart.Width - 14.0;
        double plotTop = yTop + topPad + 6.0;
        double legendSpace = chart.Series.Count > 0 ? 20.0 : 0.0;
        double plotBottom = yTop + chart.Height - 22.0 - legendSpace;
        double plotWidth = Math.Max(20.0, plotRight - plotLeft);
        double plotHeight = Math.Max(20.0, plotBottom - plotTop);

        double minVal = 0.0;
        double maxVal = 0.0;
        bool hasAny = false;
        foreach ((_, double[] values) in chart.Series)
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

        var axisColor = new PdfColor(0.39, 0.45, 0.55);
        page.Line(plotLeft, plotTop, plotLeft, plotBottom, 0.8, axisColor);
        page.Line(plotLeft, zeroY, plotRight, zeroY, 0.8, axisColor);

        RunStyle tickStyle = new(chart.LabelStyle.FontName, 7.5, false, false, false, axisColor, null);
        DrawLabelText(page, maxVal.ToString("0.##", CultureInfo.InvariantCulture), tickStyle, plotLeft - 4.0, plotTop + 2.0, centered: false, rightAlign: true);
        DrawLabelText(page, "0", tickStyle, plotLeft - 4.0, zeroY, centered: false, rightAlign: true);

        int catCount = chart.Categories.Count;
        int seriesCount = chart.Series.Count;
        if (catCount > 0 && seriesCount > 0)
        {
            double groupWidth = plotWidth / catCount;
            if (chart.Kind is PdfChartKind.Line or PdfChartKind.Area)
            {
                for (int s = 0; s < seriesCount; s++)
                {
                    PdfColor strokeColor = s_chartColors[s % s_chartColors.Length];
                    double[] values = chart.Series[s].Values;
                    var linePoints = new List<(double X, double YTop)>(catCount);
                    for (int c = 0; c < catCount && c < values.Length; c++)
                    {
                        linePoints.Add((plotLeft + ((c + 0.5) * groupWidth), MapY(values[c])));
                    }

                    if (chart.Kind == PdfChartKind.Area && linePoints.Count >= 2)
                    {
                        var areaPoints = new List<(double X, double YTop)>(linePoints.Count + 2)
                        {
                            (linePoints[0].X, zeroY),
                        };
                        areaPoints.AddRange(linePoints);
                        areaPoints.Add((linePoints[linePoints.Count - 1].X, zeroY));
                        page.FilledPolygon(areaPoints, s_chartSoftAreaColors[s % s_chartSoftAreaColors.Length], null, 0);
                    }

                    page.Polyline(linePoints, 1.5, strokeColor);
                    foreach ((double px, double py) in linePoints)
                    {
                        page.Ellipse(px - 2.0, py - 2.0, 4.0, 4.0, strokeColor, null, 0);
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
                        double[] values = chart.Series[s].Values;
                        if (c >= values.Length)
                        {
                            continue;
                        }

                        double yVal = MapY(values[c]);
                        double rectY = Math.Min(yVal, zeroY);
                        double rectH = Math.Max(1.0, Math.Abs(zeroY - yVal));
                        double rectX = groupStart + (s * barWidth);
                        page.FilledRectangle(rectX, rectY, Math.Max(1.5, barWidth - 1.0), rectH, s_chartColors[s % s_chartColors.Length], null, 0);
                    }
                }
            }

            RunStyle labelStyle = new(chart.LabelStyle.FontName, 7.5, false, false, false, PdfColor.Black, null);
            for (int c = 0; c < catCount; c++)
            {
                double cx = plotLeft + ((c + 0.5) * groupWidth);
                DrawLabelText(page, chart.Categories[c], labelStyle, cx, plotBottom + 10.0, centered: true);
            }
        }

        if (seriesCount > 0)
        {
            double lx = plotLeft;
            double ly = yTop + chart.Height - 10.0;
            RunStyle legendStyle = new(chart.LabelStyle.FontName, 7.5, false, false, false, PdfColor.Black, null);
            for (int s = 0; s < seriesCount && lx < x + chart.Width - 24.0; s++)
            {
                page.FilledRectangle(lx, ly - 5.0, 7.0, 7.0, s_chartColors[s % s_chartColors.Length], null, 0);
                double widthUsed = DrawLabelText(page, chart.Series[s].Name, legendStyle, lx + 10.0, ly - 1.5, centered: false);
                lx += 16.0 + widthUsed;
            }
        }
    }

    private void DrawPieOrRingChart(PdfPageBuilder page, ChartInline chart, double x, double yTop, double topPad)
    {
        if (chart.Series.Count == 0)
        {
            return;
        }

        double[] values = chart.Series[0].Values;
        double total = 0.0;
        for (int i = 0; i < values.Length; i++)
        {
            total += Math.Max(0.0, values[i]);
        }

        double availH = Math.Max(30.0, chart.Height - topPad - 12.0);
        double radius = Math.Min(chart.Width * 0.28, availH * 0.44);
        double cx = x + Math.Max(radius + 14.0, chart.Width * 0.35);
        double cy = yTop + topPad + (availH / 2.0);
        var white = new PdfColor(1, 1, 1);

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
                page.PieSlice(cx, cy, radius, angle, angle + sweep, s_chartColors[i % s_chartColors.Length], white, 0.8);
                angle += sweep;
            }

            if (chart.Kind == PdfChartKind.Ring)
            {
                double innerR = radius * 0.48;
                page.Ellipse(cx - innerR, cy - innerR, innerR * 2.0, innerR * 2.0, white, null, 0);
            }
        }

        double lx = cx + radius + 16.0;
        double ly = yTop + topPad + 14.0;
        RunStyle legendStyle = new(chart.LabelStyle.FontName, 7.5, false, false, false, PdfColor.Black, null);
        for (int i = 0; i < chart.Categories.Count && ly < yTop + chart.Height - 6.0; i++)
        {
            page.FilledRectangle(lx, ly - 5.0, 7.0, 7.0, s_chartColors[i % s_chartColors.Length], null, 0);
            DrawLabelText(page, chart.Categories[i], legendStyle, lx + 10.0, ly - 1.5, centered: false);
            ly += 12.0;
        }
    }

    private double DrawLabelText(
        PdfPageBuilder page,
        string text,
        RunStyle style,
        double anchorX,
        double middleYTop,
        bool centered,
        bool rightAlign = false)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var atoms = new List<Atom>();
        AppendText(atoms, new TextInline(text.Trim(), style, false));
        double totalWidth = 0;
        foreach (Atom atom in atoms)
        {
            if (atom.Font is not null)
            {
                totalWidth += atom.Width;
            }
        }

        if (totalWidth <= 0)
        {
            return 0;
        }

        double currentX = centered
            ? anchorX - (totalWidth / 2.0)
            : rightAlign ? anchorX - totalWidth : anchorX;
        double labelBaseline = middleYTop + (style.Size * 0.35);
        PdfColor textColor = style.Color ?? PdfColor.Black;
        int index = 0;
        while (index < atoms.Count)
        {
            PdfFontResource? font = atoms[index].Font;
            if (font is null)
            {
                currentX += atoms[index].Width;
                index++;
                continue;
            }

            var run = new List<(int Glyph, int CodePoint)>();
            double runWidth = 0;
            while (index < atoms.Count && ReferenceEquals(atoms[index].Font, font))
            {
                run.Add((atoms[index].Glyph, atoms[index].CodePoint));
                runWidth += atoms[index].Width;
                index++;
            }

            page.Text(font, style.Size, currentX, labelBaseline, run, style.Bold, style.Italic, textColor);
            currentX += runWidth;
        }

        return totalWidth;
    }

    // ---------- 表格 ----------

    private sealed class CellLayout
    {
        internal TableCellModel Model = null!;
        internal int Row;
        internal List<(LineBox Line, double GapBefore)> Lines = [];
        internal double ContentHeight;
        internal int RowSpan = 1;
    }

    private void FlowTable(TableBlock table)
    {
        int columns = Math.Max(1, table.Columns);
        double columnWidth = Math.Max(28, ContentWidth / columns);
        double originX = _margin;
        int rowCount = table.Rows.Count;
        var cellsByRow = new List<CellLayout>[rowCount];
        var rowHeights = new double[rowCount];
        for (int r = 0; r < rowCount; r++)
        {
            cellsByRow[r] = [];
            foreach (TableCellModel cell in table.Rows[r].Cells)
            {
                int column = Math.Min(cell.Column, columns - 1);
                int columnSpan = Math.Max(1, Math.Min(cell.ColumnSpan, columns - column));
                var layout = new CellLayout { Model = cell, Row = r, RowSpan = Math.Max(1, Math.Min(cell.RowSpan, rowCount - r)) };
                double innerWidth = Math.Max(10, (columnWidth * columnSpan) - (2 * CellPaddingX));
                double total = 0;
                bool firstBlock = true;
                foreach (ParagraphBlock block in cell.Blocks)
                {
                    List<LineBox> lines = BreakLines(block, innerWidth);
                    for (int i = 0; i < lines.Count; i++)
                    {
                        double gap = i == 0 && !firstBlock ? block.SpaceBefore : 0;
                        layout.Lines.Add((lines[i], gap));
                        total += gap + lines[i].Height;
                    }

                    total += block.SpaceAfter;
                    firstBlock = false;
                }

                layout.ContentHeight = total;
                cellsByRow[r].Add(layout);
            }
        }

        // 列高：先看不跨列的儲存格，再把跨列儲存格不足的高度補在其最後一列。
        for (int r = 0; r < rowCount; r++)
        {
            double height = 0;
            foreach (CellLayout cell in cellsByRow[r])
            {
                if (cell.RowSpan == 1)
                {
                    height = Math.Max(height, cell.ContentHeight + (2 * CellPaddingY));
                }
            }

            rowHeights[r] = Math.Max(height, 14);
        }

        for (int r = 0; r < rowCount; r++)
        {
            foreach (CellLayout cell in cellsByRow[r])
            {
                if (cell.RowSpan <= 1)
                {
                    continue;
                }

                double have = 0;
                for (int k = r; k < r + cell.RowSpan; k++)
                {
                    have += rowHeights[k];
                }

                double need = cell.ContentHeight + (2 * CellPaddingY);
                if (need > have)
                {
                    rowHeights[r + cell.RowSpan - 1] += need - have;
                }
            }
        }

        double pageContent = Bottom - Top;
        int headerRows = 0;
        while (headerRows < rowCount && table.Rows[headerRows].IsHeader)
        {
            headerRows++;
        }

        double headerHeight = 0;
        for (int r = 0; r < headerRows; r++)
        {
            headerHeight += rowHeights[r];
        }

        if (headerHeight > pageContent / 2)
        {
            headerRows = 0;
            headerHeight = 0;
        }

        _y += 4;
        int row = 0;
        while (row < rowCount)
        {
            // 以跨列儲存格把相連的列組成一個不可分割的區塊。
            int groupEnd = row;
            for (int r = row; r <= groupEnd; r++)
            {
                foreach (CellLayout cell in cellsByRow[r])
                {
                    groupEnd = Math.Max(groupEnd, Math.Min(rowCount - 1, r + cell.RowSpan - 1));
                }
            }

            double groupHeight = 0;
            for (int r = row; r <= groupEnd; r++)
            {
                groupHeight += rowHeights[r];
            }

            if (groupHeight > pageContent)
            {
                // 單一區塊比整頁還高：改成逐列處理，且取消跨列，內容以行為單位切開。
                for (int r = row; r <= groupEnd; r++)
                {
                    foreach (CellLayout cell in cellsByRow[r])
                    {
                        cell.RowSpan = 1;
                    }

                    FlowTallRow(cellsByRow[r], originX, columnWidth, columns, table.Rows[r].IsHeader);
                }

                row = groupEnd + 1;
                continue;
            }

            // 第一個內容區塊與標題列一起移到下一頁，避免標題列孤立在頁底。
            if (row == 0 && headerRows > 0 && headerHeight + FirstBodyHeight(cellsByRow, rowHeights, headerRows, rowCount) > Bottom - _y && _y > Top)
            {
                NewPage();
            }

            if (_y + groupHeight > Bottom && _y > Top)
            {
                NewPage();
                if (row >= headerRows && headerRows > 0 && _y + headerHeight + groupHeight <= Bottom)
                {
                    DrawRowRange(cellsByRow, rowHeights, 0, headerRows - 1, originX, columnWidth, columns);
                }
            }

            DrawRowRange(cellsByRow, rowHeights, row, groupEnd, originX, columnWidth, columns);
            row = groupEnd + 1;
        }

        _y += 6;
    }

    private static double FirstBodyHeight(List<CellLayout>[] cellsByRow, double[] rowHeights, int headerRows, int rowCount)
    {
        if (headerRows >= rowCount)
        {
            return 0;
        }

        int end = headerRows;
        for (int r = headerRows; r <= end; r++)
        {
            foreach (CellLayout cell in cellsByRow[r])
            {
                end = Math.Max(end, Math.Min(rowCount - 1, r + cell.RowSpan - 1));
            }
        }

        double height = 0;
        for (int r = headerRows; r <= end; r++)
        {
            height += rowHeights[r];
        }

        return height;
    }

    private void DrawRowRange(List<CellLayout>[] cellsByRow, double[] rowHeights, int firstRow, int lastRow, double originX, double columnWidth, int columns)
    {
        double rowTop = _y;
        var tops = new double[lastRow - firstRow + 2];
        tops[0] = rowTop;
        for (int r = firstRow; r <= lastRow; r++)
        {
            tops[r - firstRow + 1] = tops[r - firstRow] + rowHeights[r];
        }

        for (int r = firstRow; r <= lastRow; r++)
        {
            foreach (CellLayout cell in cellsByRow[r])
            {
                int column = Math.Min(cell.Model.Column, columns - 1);
                int columnSpan = Math.Max(1, Math.Min(cell.Model.ColumnSpan, columns - column));
                double x = originX + (column * columnWidth);
                double width = columnWidth * columnSpan;
                int endRow = Math.Min(lastRow, r + cell.RowSpan - 1);
                double top = tops[r - firstRow];
                double height = tops[endRow - firstRow + 1] - top;
                _page.Rectangle(x, top, width, height, 0.5, PdfColor.Gray);
                DrawCellLines(_page, cell.Lines, x + CellPaddingX, top + CellPaddingY, 0, cell.Lines.Count);
            }
        }

        _y = tops[lastRow - firstRow + 1];
    }

    private void DrawCellLines(PdfPageBuilder page, List<(LineBox Line, double GapBefore)> lines, double x, double top, int from, int to)
    {
        double y = top;
        for (int i = from; i < to; i++)
        {
            y += lines[i].GapBefore;
            DrawLine(page, lines[i].Line, x, y);
            y += lines[i].Line.Height;
        }
    }

    /// <summary>
    /// 單列比整頁還高：逐頁切出能放下的行，邊框畫在每一頁的片段上。
    /// </summary>
    private void FlowTallRow(List<CellLayout> cells, double originX, double columnWidth, int columns, bool isHeader)
    {
        _ = isHeader;
        var consumed = new int[cells.Count];
        bool remaining = true;
        while (remaining)
        {
            if (_y + 30 > Bottom)
            {
                NewPage();
            }

            double available = Bottom - _y - (2 * CellPaddingY);
            double used = 0;
            remaining = false;
            var take = new int[cells.Count];
            for (int c = 0; c < cells.Count; c++)
            {
                double height = 0;
                int index = consumed[c];
                while (index < cells[c].Lines.Count)
                {
                    double next = cells[c].Lines[index].GapBefore + cells[c].Lines[index].Line.Height;
                    if (height + next > available && index > consumed[c])
                    {
                        break;
                    }

                    height += next;
                    index++;
                }

                take[c] = index;
                used = Math.Max(used, height);
                if (index < cells[c].Lines.Count)
                {
                    remaining = true;
                }
            }

            double rowHeight = used + (2 * CellPaddingY);
            for (int c = 0; c < cells.Count; c++)
            {
                int column = Math.Min(cells[c].Model.Column, columns - 1);
                int columnSpan = Math.Max(1, Math.Min(cells[c].Model.ColumnSpan, columns - column));
                double x = originX + (column * columnWidth);
                _page.Rectangle(x, _y, columnWidth * columnSpan, rowHeight, 0.5, PdfColor.Gray);
                DrawCellLines(_page, cells[c].Lines, x + CellPaddingX, _y + CellPaddingY, consumed[c], take[c]);
                consumed[c] = take[c];
            }

            _y += rowHeight;
            if (remaining)
            {
                NewPage();
            }
        }
    }

    // ---------- 整份文件 ----------

    internal static string BuildUri(string url)
    {
        var sb = new StringBuilder(url.Length);
        foreach (byte b in Encoding.UTF8.GetBytes(url))
        {
            if (b > 0x20 && b < 0x7F)
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return sb.ToString();
    }
}
