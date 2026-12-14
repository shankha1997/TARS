using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.DocumentProcessing.Brd;

/// <summary>One rebuilt line of a PDF page, with the layout evidence used to spot headings (Left/Right/Top/Bottom in PDF points).</summary>
public sealed record PdfLine(string Text, double FontSize, bool Bold, bool TableLike, bool ParagraphBreakBefore, double Left = 0, double Right = 0,
                             IReadOnlyList<PdfCell>? Cells = null, double Top = 0, double Bottom = 0);

/// <summary>One cell of a line split at wide gaps (a single-cell line is plain text), with its horizontal extent.</summary>
public sealed record PdfCell(string Text, double Left, double Right);

/// <summary>One image extracted from a PDF page before cross-page watermark filtering and caption pairing.</summary>
public sealed record PdfExtractedImage(int PageNumber, int OrderOnPage, double Top, double Bottom, double Left, double TopDownY,
                                       int Width, int Height, string ContentType, string Sha256, byte[] Bytes);

/// <summary>What PdfPig made of one page (Width/Height in PDF points; 0 when unknown).</summary>
public sealed record PdfPageRead(int PageNumber, IReadOnlyList<PdfLine> Lines, PageAssessment Assessment, double Width = 0, double Height = 0);

/// <summary>
/// PDF text-layer reading, ported from D:\Reader: PdfPageTextExtractor (words → lines by baseline → paragraphs by gap),
/// TextQualityAnalyzer (is the layer trustworthy?) and PdfPageSplitter (mini-PDFs for OCR). TARS adds heading detection
/// from font size / bold, "cell | cell" table rows, and removal of running headers and footers.
/// </summary>
public static partial class PdfBrdReader
{
    public static IReadOnlyList<PdfPageRead> ReadPages(PdfDocument doc)
    {
        var pages = new List<PdfPageRead>();
        foreach (var page in doc.GetPages())
        {
            IReadOnlyList<PdfLine> lines;
            try { lines = ExtractLines(page); }
            catch (Exception ex)
            {
                // A damaged page: let OCR try it rather than failing the whole BRD.
                pages.Add(new PdfPageRead(page.Number, [], new PageAssessment(true, $"PdfPig could not read the page ({ex.Message})", PageTextKind.Garbled)));
                continue;
            }
            var text = string.Join("\n", lines.Select(l => l.Text));
            var fonts = page.Letters.Select(l => l.FontName).OfType<string>().Distinct();
            var images = SafeImageCount(page);
            pages.Add(new PdfPageRead(page.Number, lines, TextQualityAnalyzer.Assess(text, fonts, images), page.Width, page.Height));
        }
        return pages;
    }

    /// <summary>Copies the given pages into a small in-memory PDF (Reader's PdfPageSplitter) so OCR gets a few hundred KB, not the whole file.</summary>
    public static byte[] ExtractPages(PdfDocument source, IReadOnlyList<int> pageNumbers)
    {
        using var builder = new PdfDocumentBuilder();
        foreach (var n in pageNumbers) builder.AddPage(source, n);
        return builder.Build();
    }

    /// <summary>Turns text-layer pages into blocks: drops running headers/footers, detects headings, keeps paragraphs.</summary>
    public static List<(int Page, List<PdfLine> Lines)> CleanPages(IReadOnlyList<PdfPageRead> textPages)
    {
        var furniture = RepeatedEdgeLines(textPages);
        return textPages.Select(p => (p.PageNumber, MergeWrappedTableRows(p.Lines
                .Where((l, i) => !HeadingDetector.IsPageFurniture(l.Text) && !(IsEdge(i, p.Lines.Count) && furniture.Contains(Shape(l.Text))))
                .ToList())))
            .ToList();
    }

    /// <summary>
    /// A table cell that wraps puts its text on several visual lines, so one row came out as
    /// "NO | Exactly 1 | Not | Hidden, saved as | …" + "MANPOWER | required | none" and the model read the columns wrongly
    /// (spec knowledge-accuracy.md). Lines with no paragraph gap between them that include a table row are merged column by
    /// column ("NO MANPOWER | Exactly 1 | Not required | Hidden, saved as none | …"). Anything ambiguous is left as it was:
    /// a full-width text line in the run, a cell spanning two columns, two cells of one line in one column, or two complete rows.
    /// </summary>
    public static List<PdfLine> MergeWrappedTableRows(List<PdfLine> lines)
    {
        var result = new List<PdfLine>(lines.Count);
        var i = 0;
        while (i < lines.Count)
        {
            var j = i + 1;
            while (j < lines.Count && !lines[j].ParagraphBreakBefore) j++;
            var run = lines.GetRange(i, j - i);
            i = j;
            var anchor = run.FirstOrDefault(l => l.TableLike);
            if (anchor is null || run.Count == 1) { result.AddRange(run); continue; }

            // A heading right above a table (no paragraph gap) must not become a cell: plain lines before the first table row
            // that start at the run's left edge or use a bigger font stay as they are; so do bigger-font lines after it.
            var runLeft = run.Min(l => l.Left);
            var em = Math.Max(anchor.FontSize, 4);
            bool Bigger(PdfLine l) => l.FontSize > anchor.FontSize * 1.1;
            var head = run.TakeWhile(l => !l.TableLike && (l.Left <= runLeft + em || Bigger(l))).ToList();
            var tail = run.Skip(head.Count).Reverse().TakeWhile(l => !l.TableLike && Bigger(l)).Reverse().ToList();
            var body = run.Skip(head.Count).Take(run.Count - head.Count - tail.Count).ToList();

            result.AddRange(head);
            if (body.Count > 1 && TryMergeRow(body, out var merged)) result.Add(merged with { ParagraphBreakBefore = body[0].ParagraphBreakBefore });
            else result.AddRange(body);
            result.AddRange(tail);
        }
        return result;
    }

    private static bool TryMergeRow(List<PdfLine> run, out PdfLine merged)
    {
        merged = run[0];
        if (!run.Any(l => l.TableLike) || run.Any(l => l.Cells is null || l.Cells.Count == 0)) return false;
        var left = run.Min(l => l.Left);
        var width = run.Max(l => l.Right) - left;
        // A plain line in the run must be one short cell fragment ("Oracle", "user"), never a sentence across the table.
        if (width <= 0 || run.Any(l => !l.TableLike && (l.Cells!.Count != 1 || l.Right - l.Left > width * 0.4))) return false;

        // Columns are seeded from the row with the most cells and keep its extents, so one wide fragment cannot stretch a
        // column over its neighbour; cells outside every seeded column start (and may widen) a column of their own.
        var anchorIndex = run.FindIndex(l => l.Cells!.Count == run.Max(x => x.Cells!.Count));
        var columns = run[anchorIndex].Cells!.Select(c => (Left: c.Left, Right: c.Right, Seeded: true, Cells: new List<(int Line, string Text)> { (anchorIndex, c.Text) })).ToList();
        foreach (var (cell, line) in run.SelectMany((l, n) => l.Cells!.Select(c => (c, n))).Where(x => x.n != anchorIndex).OrderBy(x => x.c.Left))
        {
            var hits = columns.Select((col, k) => (col, k)).Where(x => cell.Left < x.col.Right && cell.Right > x.col.Left).ToList();
            if (hits.Count > 1) return false;                                           // spans two columns
            if (hits.Count == 0) { columns.Add((cell.Left, cell.Right, false, [(line, cell.Text)])); continue; }
            var (col, k) = hits[0];
            if (col.Cells.Any(c => c.Line == line)) return false;                       // two cells of one line in one column
            col.Cells.Add((line, cell.Text));
            if (!col.Seeded) columns[k] = (Math.Min(col.Left, cell.Left), Math.Max(col.Right, cell.Right), false, col.Cells);
        }
        if (columns.Count < 2 || run.Count(l => l.Cells!.Count == columns.Count) > 1) return false;   // two complete rows
        // Separate rows of a tight table look like wrapped lines. When the widest line has a first-column value, a cell can
        // wrap once, but two more lines with first-column values are new rows ("Name | Text", "Age | Number" under a header).
        // (A vertically centred header row has no first-column value on its widest line: "Manpower / type" around it is one cell.)
        var first = columns.OrderBy(c => c.Left).First();
        if (first.Cells.Any(c => c.Line == anchorIndex) && first.Cells.Count(c => c.Line != anchorIndex) > 1) return false;

        var ordered = columns.OrderBy(c => c.Left).ToList();
        var cells = ordered.Select(c => new PdfCell(string.Join(" ", c.Cells.OrderBy(x => x.Line).Select(x => x.Text)), c.Left, c.Right)).ToList();
        var anchor = run.First(l => l.TableLike);
        merged = new PdfLine(string.Join(" | ", cells.Select(c => c.Text)), anchor.FontSize, run.All(l => l.Bold), true,
                             run[0].ParagraphBreakBefore, left, left + width, cells, run.Max(l => l.Top), run.Min(l => l.Bottom));
        return true;
    }

    /// <summary>Median letter size across all text pages: the "body" size that headings are compared with.</summary>
    public static double BodyFontSize(IEnumerable<PdfLine> lines)
    {
        var sizes = lines.Where(l => l.Text.Length >= 20).Select(l => l.FontSize).Where(s => s > 0).OrderBy(s => s).ToList();
        return sizes.Count == 0 ? 0 : sizes[sizes.Count / 2];
    }

    public static bool IsHeadingLine(PdfLine line, double bodySize, out string title)
    {
        title = line.Text.Trim().TrimEnd(':').Trim();
        // A row with column gaps is a table row (often an ALL-CAPS header row), never a section heading.
        if (line.TableLike) return false;
        if (HeadingDetector.IsHeading(line.Text, out title)) return true;
        title = line.Text.Trim().TrimEnd(':').Trim();
        if (!HeadingDetector.HasHeadingShape(line.Text)) return false;
        if (bodySize > 0 && line.FontSize >= bodySize * 1.15) return true;
        var words = line.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return line.Bold && words <= 10 && line.ParagraphBreakBefore;
    }

    /// <summary>
    /// <see cref="IsHeadingLine"/> plus the line's neighbours and position (spec knowledge-accuracy.md AC-7). A heading-shaped line
    /// is still body text when it is the first line of a wrapping sentence (the next line goes on in lowercase — a bold lede
    /// such as "A requisition has four statuses: … Synced is"), a wrapped table cell (right under a table
    /// row with no paragraph gap — "USER (+ CC)"), or, for headings without a section number, a short line away from the page's
    /// left text margin that is not centred (a wrapped column header such as "Oracle").
    /// </summary>
    public static bool IsHeadingAt(IReadOnlyList<PdfLine> lines, int index, double bodySize, double leftMargin, double pageWidth, out string title)
    {
        var line = lines[index];
        if (!IsHeadingLine(line, bodySize, out title)) return false;
        // A numbered heading ("3.2 Validations", "FR-T3 Columns") stays a heading even when a lowercase bullet or a tight table follows.
        if (NumberedHeading().IsMatch(title)) return true;
        // No paragraph-gap test here: the gap is measured against the next line's first word, and a short lowercase word ("a")
        // is so low that every wrap looks like a paragraph break. Body text, and so a heading's next line, starts uppercase.
        if (index + 1 < lines.Count && ContinuesSentence(lines[index + 1].Text)) return false;
        if (index > 0 && lines[index - 1].TableLike && !line.ParagraphBreakBefore) return false;
        if (line.Right <= 0) return true;
        var tolerance = Math.Max(line.FontSize, 6) * 2;
        var atMargin = line.Left <= leftMargin + tolerance;
        var centred = pageWidth > 0 && Math.Abs((line.Left + line.Right) / 2 - pageWidth / 2) <= tolerance;
        return atMargin || centred;
    }

    /// <summary>Left edge of the page's text column: the smallest start of a non-table line (page furniture is already removed;
    /// a wide table whose cells start further left must not move the margin).</summary>
    public static double LeftMargin(IReadOnlyList<PdfLine> lines)
    {
        var text = lines.Where(l => !l.TableLike).ToList();
        return text.Count > 0 ? text.Min(l => l.Left) : lines.Count > 0 ? lines.Min(l => l.Left) : 0;
    }

    /// <summary>The line goes on with a sentence: its first character is a lowercase letter (a bullet "•", "-" or a number is not).</summary>
    private static bool ContinuesSentence(string s)
    {
        var t = s.TrimStart();
        return t.Length > 0 && char.IsLetter(t[0]) && char.IsLower(t[0]);
    }

    // "14 Status lifecycle", "3.2 Leave balance", "FR-T3 Columns", "BR-07 …": numbered headings keep working in any column.
    [GeneratedRegex(@"^(\d{1,2}(\.\d{1,2}){0,4}\.?|[A-Z]{1,4}-[A-Z]{0,2}\d{1,3}[A-Za-z]?)\s+\S")]
    private static partial Regex NumberedHeading();

    // ---------------- line rebuilding (Reader's PdfPageTextExtractor + layout evidence) ----------------
    private static IReadOnlyList<PdfLine> ExtractLines(Page page)
    {
        var words = page.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToList();
        if (words.Count == 0) return [];

        // PDF y grows upward, so "top of page first" = Bottom descending.
        var rows = new List<List<Word>>();
        foreach (var word in words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
        {
            var current = rows.Count > 0 ? rows[^1] : null;
            if (current is not null && SameLine(current[0], word)) current.Add(word);
            else rows.Add([word]);
        }

        var result = new List<PdfLine>();
        Word? previousFirst = null;
        foreach (var row in rows)
        {
            var ordered = row.OrderBy(w => w.BoundingBox.Left).ToList();
            var first = ordered[0];
            var paragraphBreak = previousFirst is null ||
                                 previousFirst.BoundingBox.Bottom - first.BoundingBox.Top > Math.Max(first.BoundingBox.Height, 1) * 1.5;

            var letters = ordered.SelectMany(w => w.Letters).ToList();
            var fontSize = letters.Count == 0 ? 0 : letters.Average(l => l.PointSize);
            var bold = letters.Count > 0 && letters.All(l => IsBoldFont(l.FontName));

            // Wide gaps between words are table columns: keep them as " | " so a rule row reads as a row.
            var text = new StringBuilder(ordered[0].Text);
            var tableLike = false;
            var cells = new List<PdfCell>();
            var cell = new StringBuilder(ordered[0].Text);
            var cellLeft = ordered[0].BoundingBox.Left;
            for (var i = 1; i < ordered.Count; i++)
            {
                var gap = ordered[i].BoundingBox.Left - ordered[i - 1].BoundingBox.Right;
                var em = Math.Max(fontSize, 4);
                if (gap > em * 1.6)
                {
                    text.Append(" | "); tableLike = true;
                    cells.Add(new PdfCell(cell.ToString(), cellLeft, ordered[i - 1].BoundingBox.Right));
                    cell.Clear(); cellLeft = ordered[i].BoundingBox.Left;
                }
                else { text.Append(' '); cell.Append(' '); }
                text.Append(ordered[i].Text);
                cell.Append(ordered[i].Text);
            }
            cells.Add(new PdfCell(cell.ToString(), cellLeft, ordered[^1].BoundingBox.Right));

            result.Add(new PdfLine(text.ToString(), fontSize, bold, tableLike, paragraphBreak, first.BoundingBox.Left, ordered[^1].BoundingBox.Right,
                                   cells, ordered.Max(w => w.BoundingBox.Top), ordered.Min(w => w.BoundingBox.Bottom)));
            previousFirst = first;
        }
        return result;
    }

    /// <summary>Extracts non-trivial PNG/JPEG images from all pages, stripping tiny icons and repeated header/footer logos (&gt;= 3 pages).</summary>
    public static List<PdfExtractedImage> ExtractDocumentImages(PdfDocument doc)
    {
        var raw = new List<PdfExtractedImage>();
        foreach (var page in doc.GetPages())
            raw.AddRange(ExtractPageImages(page));
        return FilterDocumentImages(raw);
    }

    public static List<PdfExtractedImage> ExtractPageImages(Page page)
    {
        var list = new List<PdfExtractedImage>();
        IEnumerable<IPdfImage> pageImages;
        try { pageImages = page.GetImages().ToList(); }
        catch { return list; }

        foreach (var img in pageImages)
        {
            try
            {
                if (img.IsImageMask) continue;
                if (img.WidthInSamples < BrdImageHelpers.MinPdfWidth || img.HeightInSamples < BrdImageHelpers.MinPdfHeight) continue;

                byte[]? bytes = null;
                string? contentType = null;
                if (img.TryGetPng(out var png) && png is { Length: > 0 })
                {
                    if (png.Length < BrdImageHelpers.MinBytes) continue;
                    bytes = png;
                    contentType = "image/png";
                }
                else
                {
                    var raw = !img.RawMemory.IsEmpty ? img.RawMemory.ToArray() : img.RawBytes.ToArray();
                    if (BrdImageHelpers.LooksLikeJpeg(raw))
                    {
                        bytes = raw;
                        contentType = "image/jpeg";
                    }
                    else if (BrdImageHelpers.LooksLikePng(raw))
                    {
                        bytes = raw;
                        contentType = "image/png";
                    }
                    else if (img.TryGetBytesAsMemory(out var decoded) && BrdImageHelpers.LooksLikeJpeg(decoded.Span))
                    {
                        bytes = decoded.ToArray();
                        contentType = "image/jpeg";
                    }
                }
                if (bytes is null || contentType is null || bytes.Length < BrdImageHelpers.MinBytes) continue;

                var w = img.WidthInSamples;
                var h = img.HeightInSamples;
                if (w <= 0 || h <= 0)
                {
                    var dims = BrdImageHelpers.ReadDimensions(bytes, contentType);
                    if (dims.Width > 0) w = dims.Width;
                    if (dims.Height > 0) h = dims.Height;
                }
                if (w < BrdImageHelpers.MinPdfWidth || h < BrdImageHelpers.MinPdfHeight) continue;

                var bounds = img.BoundingBox;
                var topDownY = page.Height > 0 ? Math.Max(0, page.Height - bounds.Top) : -bounds.Top;
                list.Add(new PdfExtractedImage(
                    page.Number,
                    0,
                    bounds.Top,
                    bounds.Bottom,
                    bounds.Left,
                    topDownY,
                    w,
                    h,
                    contentType,
                    BrdImageHelpers.Sha256Hex(bytes),
                    bytes));
            }
            catch
            {
                // Skip unreadable or unsupported XObject encodings gracefully without failing the upload.
            }
        }

        // Deduplicate identical hashes on the same page, keeping top-to-bottom order.
        var deduped = new List<PdfExtractedImage>(list.Count);
        var seenPageHashes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in list.OrderBy(i => i.TopDownY).ThenBy(i => i.Left))
        {
            if (seenPageHashes.Add(item.Sha256))
                deduped.Add(item);
        }
        return deduped;
    }

    public static List<PdfExtractedImage> FilterDocumentImages(IEnumerable<PdfExtractedImage> images)
    {
        var all = images.ToList();
        if (all.Count == 0) return all;

        // Deduplicate per page first, then drop hashes appearing on >= 3 distinct pages (watermarks / header logos).
        var perPage = all
            .GroupBy(i => (i.PageNumber, i.Sha256))
            .Select(g => g.OrderBy(i => i.TopDownY).ThenBy(i => i.Left).First())
            .ToList();

        var repeatedHashes = perPage
            .GroupBy(i => i.Sha256, StringComparer.Ordinal)
            .Where(g => g.Select(i => i.PageNumber).Distinct().Count() >= BrdImageHelpers.RepeatedPageThreshold)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

        var filtered = new List<PdfExtractedImage>(perPage.Count);
        foreach (var pageGroup in perPage.Where(i => !repeatedHashes.Contains(i.Sha256)).GroupBy(i => i.PageNumber).OrderBy(g => g.Key))
        {
            var order = 1;
            foreach (var img in pageGroup.OrderBy(i => i.TopDownY).ThenBy(i => i.Left))
                filtered.Add(img with { OrderOnPage = order++ });
        }
        return filtered;
    }

    // Same line when baselines are within half a word height (Reader's rule).
    private static bool SameLine(Word a, Word b) => Math.Abs(a.BoundingBox.Bottom - b.BoundingBox.Bottom) < Math.Max(Math.Min(a.BoundingBox.Height, b.BoundingBox.Height), 1) * 0.5;

    private static bool IsBoldFont(string? fontName) =>
        fontName is not null && (fontName.Contains("Bold", StringComparison.OrdinalIgnoreCase) || fontName.Contains("Black", StringComparison.OrdinalIgnoreCase) ||
                                 fontName.Contains("Heavy", StringComparison.OrdinalIgnoreCase) || fontName.Contains("Semibold", StringComparison.OrdinalIgnoreCase));

    private static int SafeImageCount(Page page)
    {
        try { return page.GetImages().Count(); }
        catch { return 0; }
    }

    // ---------------- running headers / footers ----------------
    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    private static string Shape(string line) => Digits().Replace(line.Trim().ToLowerInvariant(), "#");

    private static bool IsEdge(int index, int count) => index < 2 || index >= count - 2;

    /// <summary>Lines in the top/bottom two rows that repeat (digits ignored) on at least 3 pages and half of all pages.</summary>
    private static HashSet<string> RepeatedEdgeLines(IReadOnlyList<PdfPageRead> pages)
    {
        var counts = new Dictionary<string, int>();
        foreach (var p in pages)
            foreach (var shape in p.Lines.Where((_, i) => IsEdge(i, p.Lines.Count)).Select(l => Shape(l.Text)).Distinct())
                counts[shape] = counts.GetValueOrDefault(shape) + 1;
        var threshold = Math.Max(3, (pages.Count + 1) / 2);
        return counts.Where(kv => kv.Value >= threshold).Select(kv => kv.Key).ToHashSet();
    }
}
