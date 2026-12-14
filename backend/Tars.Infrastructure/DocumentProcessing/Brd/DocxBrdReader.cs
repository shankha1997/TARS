using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;

using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.DocumentProcessing.Brd;

/// <summary>
/// Word BRDs. From D:\Reader's DocxTextExtractor: read w:t runs whose NEAREST paragraph is the current one (text boxes are
/// not counted twice), and take page numbers from explicit page breaks and Word's own LastRenderedPageBreak, never counting
/// an empty page. TARS adds Word heading styles / outline levels driving SectionPath, column-header tables, and embedded
/// diagram/screenshot extraction with nearby caption pairing.
/// </summary>
public static class DocxBrdReader
{
    public static BrdReadResult Read(byte[] data)
    {
        using var ms = new MemoryStream(data);
        WordprocessingDocument doc;
        try { doc = WordprocessingDocument.Open(ms, isEditable: false); }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or FileFormatException)
        {
            throw new BrdReadException("This .docx file is damaged or password-protected and can't be opened.");
        }
        using (doc)
        {
            var main = doc.MainDocumentPart!;
            var body = main?.Document?.Body ?? throw new BrdReadException("The .docx file has no document body.");
            var walker = new Walker(main!, HeadingStyles(main!));
            walker.Walk(body);
            walker.Flush();
            var (blocks, images) = walker.FinalizeBlocksAndImages();
            return new BrdReadResult(blocks, Math.Max(1, walker.LastPageWithText), 0, 0, [], images);
        }
    }

    /// <summary>Style ids that are headings: name "heading n"/"title", or an outline level 0–8 (works for localized style names).</summary>
    private static HashSet<string> HeadingStyles(MainDocumentPart main)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var styles = main.StyleDefinitionsPart?.Styles?.Elements<Style>() ?? [];
        foreach (var s in styles)
        {
            var id = s.StyleId?.Value;
            if (id is null) continue;
            var name = s.StyleName?.Val?.Value ?? "";
            var outline = s.StyleParagraphProperties?.OutlineLevel?.Val?.Value;
            if (name.StartsWith("heading", StringComparison.OrdinalIgnoreCase) || name.Equals("title", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) || id.Equals("Title", StringComparison.OrdinalIgnoreCase) ||
                outline is >= 0 and <= 8)
                set.Add(id);
        }
        return set;
    }

    private sealed class CapturedDocxImage(int blockIndex, int page, string? section, string contentType, int width, int height, string sha256, byte[] bytes, string? precedingLine)
    {
        public int BlockIndex { get; set; } = blockIndex;
        public int Page { get; } = page;
        public string? Section { get; } = section;
        public string ContentType { get; } = contentType;
        public int Width { get; } = width;
        public int Height { get; } = height;
        public string Sha256 { get; } = sha256;
        public byte[] Bytes { get; } = bytes;
        public string? PrecedingLine { get; } = precedingLine;
        public string? ExplicitCaption { get; set; }
        public int OrderOnPage { get; set; }
    }

    private sealed class Walker(MainDocumentPart mainPart, HashSet<string> headingStyles)
    {
        private sealed record BlockEntry(int Page, string? Section, StringBuilder Text, List<CapturedDocxImage> Images);

        private readonly List<BlockEntry> _blocks = [];
        private readonly List<CapturedDocxImage> _capturedImages = [];
        private readonly List<CapturedDocxImage> _awaitingNextParagraph = [];
        private readonly List<CapturedDocxImage> _currentImages = [];
        private readonly HashSet<(int Page, string Sha256)> _seenPageHashes = [];
        private readonly SectionPath _path = new();
        private readonly StringBuilder _current = new();
        private string? _lastBodyLine;
        public int LastPageWithText { get; private set; }
        private int _page = 1;
        private bool _pageHasText;
        private string? _section;

        public void Walk(OpenXmlElement parent)
        {
            foreach (var child in parent.ChildElements)
            {
                switch (child)
                {
                    case Paragraph p: Paragraph(p); break;
                    case Table t: Table(t); break;
                    case SectionProperties: break;
                    default: if (child.HasChildren) Walk(child); break;     // content controls, custom XML blocks
                }
            }
        }

        private void Paragraph(Paragraph p)
        {
            if (p.ParagraphProperties?.PageBreakBefore is { } pbb && (pbb.Val?.Value ?? true)) PageBreak();

            var text = new StringBuilder();
            var paraBlips = new List<string>();
            foreach (var run in OwnRuns(p))
            {
                foreach (var el in run.ChildElements)
                {
                    switch (el)
                    {
                        case Text t: text.Append(t.Text); break;
                        case TabChar: text.Append(' '); break;
                        case Break br when br.Type?.Value == BreakValues.Page:
                            Emit(text.ToString(), p, paraBlips);
                            text.Clear();
                            paraBlips.Clear();
                            PageBreak();
                            break;
                        case Break or CarriageReturn: text.Append('\n'); break;
                        case LastRenderedPageBreak:
                            Emit(text.ToString(), p, paraBlips);
                            text.Clear();
                            paraBlips.Clear();
                            PageBreak();
                            break;
                        default:
                            foreach (var blip in el.Descendants<A.Blip>())
                            {
                                var relId = blip.Embed?.Value;
                                if (!string.IsNullOrWhiteSpace(relId)) paraBlips.Add(relId);
                            }
                            break;
                    }
                }
            }
            Emit(text.ToString(), p, paraBlips);

            // Text boxes: their paragraphs live inside this paragraph's runs; read them after it.
            foreach (var nested in p.Descendants<Paragraph>().Where(d => d.Ancestors<Paragraph>().FirstOrDefault() == p))
                Paragraph(nested);
        }

        private void Emit(string raw, Paragraph p, List<string> blipRelIds)
        {
            var text = raw.Trim();
            if (text.Length > 0)
            {
                ResolveAwaitingCaptions(text);
                if (IsHeading(p, text, out var title))
                {
                    Flush();
                    _section = _path.Next(title);
                    _lastBodyLine = title;
                    MarkText();
                    ExtractBlips(blipRelIds);
                    return;
                }
                Append(text);
                _lastBodyLine = text;
            }
            ExtractBlips(blipRelIds);
        }

        private void ResolveAwaitingCaptions(string followingLine)
        {
            if (_awaitingNextParagraph.Count == 0) return;
            if (BrdImageHelpers.IsExplicitCaption(followingLine))
            {
                foreach (var img in _awaitingNextParagraph)
                    img.ExplicitCaption ??= followingLine;
            }
            _awaitingNextParagraph.Clear();
        }

        private void ExtractBlips(List<string> blipRelIds)
        {
            if (blipRelIds.Count == 0) return;
            foreach (var relId in blipRelIds)
            {
                try
                {
                    if (!mainPart.TryGetPartById(relId, out var part) || part is not ImagePart imgPart) continue;
                    var contentType = imgPart.ContentType.ToLowerInvariant() switch
                    {
                        "image/png" => "image/png",
                        "image/jpeg" or "image/jpg" => "image/jpeg",
                        _ => null
                    };
                    if (contentType is null) continue;

                    using var stream = imgPart.GetStream();
                    using var ms = new MemoryStream();
                    stream.CopyTo(ms);
                    var bytes = ms.ToArray();
                    if (bytes.Length < BrdImageHelpers.MinBytes) continue;

                    var sha = BrdImageHelpers.Sha256Hex(bytes);
                    if (!_seenPageHashes.Add((_page, sha))) continue;

                    var (w, h) = BrdImageHelpers.ReadDimensions(bytes, contentType);
                    var precCaption = _lastBodyLine is not null && BrdImageHelpers.IsExplicitCaption(_lastBodyLine) ? _lastBodyLine : null;
                    var captured = new CapturedDocxImage(_blocks.Count, _page, _section, contentType, w, h, sha, bytes, precCaption ?? _lastBodyLine);
                    if (precCaption is not null) captured.ExplicitCaption = precCaption;
                    _capturedImages.Add(captured);
                    _currentImages.Add(captured);
                    if (precCaption is null) _awaitingNextParagraph.Add(captured);
                    MarkText();
                }
                catch
                {
                    // Skip broken or unsupported embedded image parts without failing the document upload.
                }
            }
        }

        private bool IsHeading(Paragraph p, string text, out string title)
        {
            title = text.TrimEnd(':').Trim();
            var styleId = p.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
            var outline = p.ParagraphProperties?.OutlineLevel?.Val?.Value;
            if ((styleId is not null && headingStyles.Contains(styleId) || outline is >= 0 and <= 8) && text.Length <= 200) return true;
            if (HeadingDetector.IsHeading(text, out var t)) { title = t; return true; }
            var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            return words <= 10 && HeadingDetector.HasHeadingShape(text) && AllBold(p);
        }

        private static bool AllBold(Paragraph p)
        {
            var runs = OwnRuns(p).Where(r => r.Elements<Text>().Any(t => !string.IsNullOrWhiteSpace(t.Text))).ToList();
            return runs.Count > 0 && runs.All(r => r.RunProperties?.Bold is { } b && (b.Val?.Value ?? true));
        }

        private void Table(Table t)
        {
            var rows = t.Elements<TableRow>().ToList();
            List<string>? header = null;
            foreach (var row in rows)
            {
                if (row.Descendants<LastRenderedPageBreak>().Any()) PageBreak();
                var cells = row.Elements<TableCell>().Select(CellText).ToList();
                var rowBlips = row.Descendants<A.Blip>().Select(b => b.Embed?.Value).Where(id => !string.IsNullOrWhiteSpace(id)).Cast<string>().ToList();

                if (!cells.All(string.IsNullOrWhiteSpace))
                {
                    string rowLine;
                    if (cells.Count == 1) rowLine = cells[0];
                    else if (header is null && rows.Count > 1 && cells.All(c => c.Length is > 0 and <= 60))
                    {
                        header = cells;
                        rowLine = "Table: " + string.Join(" | ", cells);
                    }
                    else if (header is not null && header.Count == cells.Count)
                        rowLine = string.Join(" · ", cells.Select((v, i) => (h: header[i], v)).Where(x => x.v.Length > 0).Select(x => $"{x.h}: {x.v}"));
                    else
                        rowLine = string.Join(" | ", cells);

                    ResolveAwaitingCaptions(rowLine);
                    Append(rowLine);
                    _lastBodyLine = rowLine;
                }
                ExtractBlips(rowBlips);
            }
        }

        private static string CellText(TableCell cell) =>
            string.Join(" / ", cell.Descendants<Paragraph>()
                .Select(p => string.Concat(OwnRuns(p).SelectMany(r => r.Elements<Text>()).Select(t => t.Text)).Trim())
                .Where(s => s.Length > 0));

        private static IEnumerable<Run> OwnRuns(Paragraph p) => p.Descendants<Run>().Where(r => r.Ancestors<Paragraph>().FirstOrDefault() == p);

        private void Append(string line)
        {
            _current.Append(line).Append('\n');
            MarkText();
        }

        private void MarkText() { _pageHasText = true; LastPageWithText = _page; }

        private void PageBreak()
        {
            if (!_pageHasText) return;     // an explicit break followed by Word's rendered break must not create an empty page
            _awaitingNextParagraph.Clear();
            Flush();
            _page++;
            _pageHasText = false;
        }

        public void Flush()
        {
            if (_current.Length == 0 && _currentImages.Count == 0) return;
            var blockIdx = _blocks.Count;
            var blockImages = new List<CapturedDocxImage>(_currentImages);
            foreach (var img in blockImages) img.BlockIndex = blockIdx;
            _blocks.Add(new BlockEntry(_page, _section, new StringBuilder(_current.ToString()), blockImages));
            _current.Clear();
            _currentImages.Clear();
        }

        public (List<BrdBlock> Blocks, List<BrdImage> Images) FinalizeBlocksAndImages()
        {
            // Filter repeated logos/watermarks appearing on >= 3 distinct pages.
            var repeated = _capturedImages
                .GroupBy(i => i.Sha256, StringComparer.Ordinal)
                .Where(g => g.Select(i => i.Page).Distinct().Count() >= BrdImageHelpers.RepeatedPageThreshold)
                .Select(g => g.Key)
                .ToHashSet(StringComparer.Ordinal);

            var kept = _capturedImages.Where(i => !repeated.Contains(i.Sha256)).ToList();
            var finalImages = new List<BrdImage>(kept.Count);
            var indexMap = new Dictionary<CapturedDocxImage, int>(ReferenceEqualityComparer.Instance);

            foreach (var pageGroup in kept.GroupBy(i => i.Page).OrderBy(g => g.Key))
            {
                var order = 1;
                foreach (var img in pageGroup)
                {
                    img.OrderOnPage = order++;
                    var caption = img.ExplicitCaption ?? BrdImageHelpers.FallbackCaption(img.Section, img.PrecedingLine, img.Page);
                    indexMap[img] = finalImages.Count;
                    finalImages.Add(new BrdImage(img.Page, img.OrderOnPage, img.Section, caption, img.ContentType,
                        img.Width, img.Height, img.Sha256, img.Bytes, img.OrderOnPage));
                }
            }

            var finalBlocks = new List<BrdBlock>(_blocks.Count);
            foreach (var b in _blocks)
            {
                var idxs = b.Images.Where(indexMap.ContainsKey).Select(img => indexMap[img]).ToList();
                var text = b.Text.ToString();
                if (string.IsNullOrWhiteSpace(text) && idxs.Count == 0) continue;
                if (string.IsNullOrWhiteSpace(text))
                    text = string.Join("\n", idxs.Select(idx => $"[Visual: {finalImages[idx].Caption}]"));
                finalBlocks.Add(new BrdBlock(b.Page, b.Section, text, idxs));
            }
            return (finalBlocks, finalImages);
        }
    }
}
