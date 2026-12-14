using System.Text;
using Microsoft.Extensions.Logging;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Exceptions;

namespace Tars.Infrastructure.DocumentProcessing.Brd;

/// <summary>
/// Reads one uploaded BRD into section-tagged, page-numbered blocks and extracted diagrams/screenshots.
/// </summary>
public sealed class BrdDocumentReader(IGeminiClientService gemini, IOptions<GeminiOptions> options, ILogger<BrdDocumentReader> log) : IBrdDocumentReader
{
    private readonly GeminiOptions _o = options.Value;

    public List<BrdChunk> Chunk(IReadOnlyList<BrdBlock> blocks, IReadOnlyList<BrdImage>? images = null) =>
        BrdChunker.Chunk(blocks, images: images);


    public async Task<BrdReadResult> ReadAsync(string fileName, byte[] data, CancellationToken ct = default, int? projectId = null)
    {
        var kind = BrdFileType.FromFileName(fileName);
        BrdFileType.EnsureSignature(kind, data);
        return kind switch
        {
            BrdFileKind.Pdf => await ReadPdfAsync(data, projectId, ct),
            BrdFileKind.Docx => DocxBrdReader.Read(data),
            BrdFileKind.Markdown => PlainTextBrdReader.Read(data, markdown: true),
            _ => PlainTextBrdReader.Read(data, markdown: false)
        };
    }

    private async Task<BrdReadResult> ReadPdfAsync(byte[] data, int? projectId, CancellationToken ct)
    {
        PdfDocument doc;
        try { doc = PdfDocument.Open(data); }
        catch (PdfDocumentEncryptedException) { throw new BrdReadException("This PDF is password-protected. Remove the password and upload again."); }
        catch (Exception ex) when (ex is PdfDocumentFormatException or InvalidOperationException) { throw new BrdReadException("This PDF is damaged and can't be read."); }

        using (doc)
        {
            var pages = PdfBrdReader.ReadPages(doc);
            var rawImages = PdfBrdReader.ExtractDocumentImages(doc);
            var warnings = new List<string>();
            var needOcr = pages.Where(p => p.Assessment.NeedsOcr).ToList();
            foreach (var p in needOcr) log.LogInformation("BRD page {Page} needs OCR: {Reason}", p.PageNumber, p.Assessment.Reason);

            var ocrText = new Dictionary<int, string>();
            var skipped = 0;
            if (needOcr.Count > 0)
            {
                if (await gemini.IsMockAsync(ct))
                {
                    skipped = needOcr.Count;
                    warnings.Add($"{needOcr.Count} scanned or unreadable page(s) skipped: Gemini is in mock mode, so OCR is off.");
                }
                else if (needOcr.Count > _o.MaxOcrPagesPerUpload)
                {
                    throw new BrdReadException($"{needOcr.Count} pages need OCR, more than the limit of {_o.MaxOcrPagesPerUpload} per upload. " +
                                               "Split the BRD, export it with a text layer, or raise Gemini:MaxOcrPagesPerUpload.");
                }
                else
                {
                    foreach (var batch in needOcr.Select(p => p.PageNumber).Chunk(Math.Max(1, _o.OcrPagesPerRequest)))
                        await OcrAsync(doc, batch, projectId, ocrText, warnings, ct);
                    skipped = needOcr.Count - ocrText.Count;
                }
            }

            var (blocks, images) = BuildBlocks(pages, ocrText, rawImages);
            return new BrdReadResult(blocks, pages.Count, ocrText.Count(kv => kv.Value.Trim().Length > 0), skipped, warnings, images);
        }
    }

    private async Task OcrAsync(PdfDocument doc, IReadOnlyList<int> batch, int? projectId, Dictionary<int, string> results, List<string> warnings, CancellationToken ct)
    {
        var pdf = PdfBrdReader.ExtractPages(doc, batch);
        if (pdf.Length > _o.OcrMaxBatchBytes && batch.Count > 1)
        {
            var half = batch.Count / 2;
            await OcrAsync(doc, batch.Take(half).ToList(), projectId, results, warnings, ct);
            await OcrAsync(doc, batch.Skip(half).ToList(), projectId, results, warnings, ct);
            return;
        }
        try
        {
            var texts = await gemini.OcrPdfPagesAsync(pdf, batch, ct, projectId: projectId);
            for (var i = 0; i < batch.Count; i++) results[batch[i]] = texts[i];
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            if (batch.Count > 1)
            {
                log.LogWarning("OCR batch {Pages} failed ({Msg}); retrying page by page", string.Join(",", batch), ex.Message);
                foreach (var page in batch) await OcrAsync(doc, [page], projectId, results, warnings, ct);
                return;
            }
            warnings.Add($"Page {batch[0]} could not be read with OCR and was skipped.");
            log.LogWarning("OCR of page {Page} failed: {Msg}", batch[0], ex.InnerException?.Message ?? ex.Message);
        }
    }

    private sealed record MutableBlock(int Page, string? Section, StringBuilder Text, List<int> ImageIndexes);

    /// <summary>Walks pages in order, carrying the current section across pages; pairs extracted images with sections and captions.</summary>
    public static (List<BrdBlock> Blocks, List<BrdImage> Images) BuildBlocks(
        IReadOnlyList<PdfPageRead> pages,
        Dictionary<int, string> ocrText,
        IReadOnlyList<PdfExtractedImage>? rawImages = null)
    {
        var textPages = pages.Where(p => !p.Assessment.NeedsOcr && p.Assessment.Kind == PageTextKind.Readable).ToList();
        var cleaned = PdfBrdReader.CleanPages(textPages).ToDictionary(p => p.Page, p => p.Lines);
        var bodySize = PdfBrdReader.BodyFontSize(cleaned.Values.SelectMany(l => l));
        var widths = pages.ToDictionary(p => p.PageNumber, p => p.Width);
        var imagesByPage = (rawImages ?? []).GroupBy(i => i.PageNumber).ToDictionary(g => g.Key, g => g.OrderBy(i => i.TopDownY).ThenBy(i => i.Left).ToList());

        var blocks = new List<MutableBlock>();
        var images = new List<BrdImage>();
        string? section = null;
        var path = new SectionPath();          // "06 Procedure 2 — … › C. Territory details section"
        var current = new StringBuilder();
        var currentPage = 0;

        MutableBlock? Flush()
        {
            var txt = current.ToString();
            current.Clear();
            if (txt.Trim().Length == 0) return null;
            var blk = new MutableBlock(currentPage, section, new StringBuilder(txt), []);
            blocks.Add(blk);
            return blk;
        }

        foreach (var page in pages.OrderBy(p => p.PageNumber))
        {
            Flush();
            currentPage = page.PageNumber;
            var sectionEnteringPage = section;
            var pageStartIdx = blocks.Count;
            var headingMarks = new List<(double Top, double Bottom, string SectionAfter)>();

            if (cleaned.TryGetValue(page.PageNumber, out var lines))
            {
                var margin = PdfBrdReader.LeftMargin(lines);
                for (var i = 0; i < lines.Count; i++)
                {
                    var line = lines[i];
                    if (PdfBrdReader.IsHeadingAt(lines, i, bodySize, margin, widths[page.PageNumber], out var title))
                    {
                        Flush();
                        section = path.Next(title);
                        headingMarks.Add((line.Top, line.Bottom, section));
                        continue;
                    }
                    if (line.ParagraphBreakBefore && current.Length > 0) current.Append('\n');
                    current.Append(line.Text).Append('\n');
                }
                Flush();

                if (imagesByPage.TryGetValue(page.PageNumber, out var pageImgs))
                {
                    foreach (var img in pageImgs)
                    {
                        var imgMid = (img.Top + img.Bottom) / 2.0;
                        var activeMark = headingMarks.LastOrDefault(h => h.Bottom >= img.Top - 4 || (h.Top + h.Bottom) / 2.0 >= imgMid);
                        var imgSection = activeMark.SectionAfter ?? sectionEnteringPage;
                        var caption = FindPdfCaption(lines, img, imgSection);

                        var imgIndex = images.Count;
                        images.Add(new BrdImage(img.PageNumber, img.OrderOnPage, imgSection, caption, img.ContentType,
                            img.Width, img.Height, img.Sha256, img.Bytes, img.TopDownY));

                        AttachImageToPageBlock(blocks, pageStartIdx, page.PageNumber, imgSection, caption, imgIndex);
                    }
                }
            }
            else if (ocrText.TryGetValue(page.PageNumber, out var text))
            {
                foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
                {
                    var line = raw.Trim();
                    if (line.Length > 0 && HeadingDetector.IsHeading(line, out var title)) { Flush(); section = path.Next(title); continue; }
                    current.Append(line).Append('\n');
                }
                Flush();

                if (imagesByPage.TryGetValue(page.PageNumber, out var pageImgs))
                {
                    foreach (var img in pageImgs)
                    {
                        var imgSection = section ?? sectionEnteringPage;
                        var caption = BrdImageHelpers.FallbackCaption(imgSection, null, page.PageNumber);
                        var imgIndex = images.Count;
                        images.Add(new BrdImage(img.PageNumber, img.OrderOnPage, imgSection, caption, img.ContentType,
                            img.Width, img.Height, img.Sha256, img.Bytes, img.TopDownY));
                        AttachImageToPageBlock(blocks, pageStartIdx, page.PageNumber, imgSection, caption, imgIndex);
                    }
                }
            }
        }
        Flush();
        return (blocks.Select(b => new BrdBlock(b.Page, b.Section, b.Text.ToString(), b.ImageIndexes)).ToList(), images);
    }

    private static void AttachImageToPageBlock(
        List<MutableBlock> blocks,
        int pageStartIdx,
        int page,
        string? imgSection,
        string caption,
        int imgIndex)
    {
        for (var k = pageStartIdx; k < blocks.Count; k++)
        {
            if (blocks[k].Page == page && string.Equals(blocks[k].Section, imgSection, StringComparison.Ordinal))
            {
                blocks[k].ImageIndexes.Add(imgIndex);
                return;
            }
        }
        blocks.Add(new MutableBlock(page, imgSection, new StringBuilder($"[Visual: {caption}]\n"), [imgIndex]));
    }

    private static string FindPdfCaption(IReadOnlyList<PdfLine> lines, PdfExtractedImage img, string? activeSection)
    {
        // Prefer closest explicit Figure/Diagram/Screenshot line right below the image, then immediately above.
        var below = lines
            .Where(l => l.Top <= img.Bottom + 14 && img.Bottom - l.Top <= 120 && BrdImageHelpers.IsExplicitCaption(l.Text))
            .OrderBy(l => Math.Abs(img.Bottom - l.Top))
            .FirstOrDefault();
        if (below is not null) return below.Text.Trim();

        var above = lines
            .Where(l => l.Bottom >= img.Top - 10 && l.Bottom - img.Top <= 90 && BrdImageHelpers.IsExplicitCaption(l.Text))
            .OrderBy(l => l.Bottom - img.Top)
            .FirstOrDefault();
        if (above is not null) return above.Text.Trim();

        var nearbyHint = lines
            .Where(l => !l.TableLike && !HeadingDetector.IsPageFurniture(l.Text) && l.Text.Trim().Length is >= 4 and <= 120)
            .OrderBy(l => l.Bottom >= img.Top ? l.Bottom - img.Top : l.Top <= img.Bottom ? img.Bottom - l.Top + 10 : 500)
            .Select(l => l.Text.Trim())
            .FirstOrDefault();
        return BrdImageHelpers.FallbackCaption(activeSection, nearbyHint, img.PageNumber);
    }
}
