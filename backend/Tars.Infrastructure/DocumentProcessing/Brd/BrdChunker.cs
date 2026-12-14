using System.Text;

using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.DocumentProcessing.Brd;

/// <summary>
/// Splits BRD blocks into overlapping chunks. The sliding window, page map and boundary rules are
/// Reader's TextChunkerService (D:\Reader\src\StorybookAgent.Application\Chunking). TARS adds one rule:
/// a chunk never crosses a section heading, so every chunk carries the heading it belongs to.
/// </summary>
public static class BrdChunker
{
    public const int DefaultTargetChars = 800;
    public const int DefaultOverlapChars = 120;

    private sealed record BlockSpan(int StartOffset, int EndOffset, int Page, IReadOnlyList<int> ImageIndexes);

    public static List<BrdChunk> Chunk(
        IReadOnlyList<BrdBlock> blocks,
        int targetChars = DefaultTargetChars,
        int overlapChars = DefaultOverlapChars,
        IReadOnlyList<BrdImage>? images = null)
    {
        if (overlapChars * 2 >= targetChars) throw new ArgumentException("Overlap must be less than half the target, or the window could stall.");
        var chunks = new List<BrdChunk>();

        // Consecutive blocks with the same section form one run of text (a section may span pages).
        var i = 0;
        while (i < blocks.Count)
        {
            var section = blocks[i].Section;
            var builder = new StringBuilder();
            var pageStarts = new List<(int Offset, int Page)>();
            var spans = new List<BlockSpan>();
            for (; i < blocks.Count && blocks[i].Section == section; i++)
            {
                var block = blocks[i];
                var text = TextNormalizer.Normalize(block.Text);
                if (text.Length == 0 && block.ImageIndexes.Count == 0) continue;
                if (text.Length == 0)
                {
                    spans.Add(new BlockSpan(builder.Length, builder.Length, block.Page, block.ImageIndexes));
                    continue;
                }
                if (builder.Length > 0) builder.Append("\n\n");           // a page/block break acts like a paragraph break
                var startOffset = builder.Length;
                pageStarts.Add((startOffset, block.Page));
                builder.Append(text);
                spans.Add(new BlockSpan(startOffset, builder.Length, block.Page, block.ImageIndexes));
            }
            if (builder.Length == 0) continue;
            ChunkRun(builder.ToString(), pageStarts, spans, section, targetChars, overlapChars, images, chunks);
        }
        return chunks;
    }

    private static void ChunkRun(
        string all,
        List<(int Offset, int Page)> pageStarts,
        List<BlockSpan> spans,
        string? section,
        int target,
        int overlap,
        IReadOnlyList<BrdImage>? images,
        List<BrdChunk> output)
    {
        var minLength = target / 2;
        var start = SkipWhitespace(all, 0);
        while (start < all.Length)
        {
            var end = TextBoundaries.FindBreak(all, start, start + minLength, start + target);
            var content = all[start..end].Trim();
            if (content.Length > 0)
            {
                var startPage = PageAt(pageStarts, start);
                var endPage = PageAt(pageStarts, end - 1);
                var attached = CollectImageIndexes(spans, start, end, startPage, endPage);
                content = AppendVisualMarkers(content, attached, images);
                output.Add(new BrdChunk(section, startPage, endPage, content, attached));
            }
            if (end >= all.Length) break;
            start = SkipWhitespace(all, TextBoundaries.NextChunkStart(all, start, end, overlap));
        }
    }

    private static List<int> CollectImageIndexes(List<BlockSpan> spans, int start, int end, int startPage, int endPage)
    {
        var seen = new HashSet<int>();
        var ordered = new List<int>();
        foreach (var sp in spans)
        {
            if (sp.ImageIndexes.Count == 0) continue;
            var overlapsOffsets = sp.EndOffset > start && sp.StartOffset < end;
            var samePageSpan = sp.Page >= startPage && sp.Page <= endPage;
            if (!overlapsOffsets && !samePageSpan) continue;
            foreach (var idx in sp.ImageIndexes)
            {
                if (idx >= 0 && seen.Add(idx)) ordered.Add(idx);
            }
        }
        return ordered;
    }

    private static string AppendVisualMarkers(string content, IReadOnlyList<int> imageIndexes, IReadOnlyList<BrdImage>? images)
    {
        if (images is null || imageIndexes.Count == 0) return content;
        var markers = new List<string>();
        foreach (var idx in imageIndexes)
        {
            if ((uint)idx >= (uint)images.Count) continue;
            var caption = images[idx].Caption?.Trim();
            if (string.IsNullOrWhiteSpace(caption)) continue;
            if (!content.Contains(caption, StringComparison.OrdinalIgnoreCase) && !markers.Contains(caption, StringComparer.OrdinalIgnoreCase))
                markers.Add(caption);
        }
        return markers.Count == 0 ? content : content + "\n" + string.Join("\n", markers.Select(m => $"[Visual: {m}]"));
    }

    /// <summary>Binary search: which page does character offset <paramref name="offset"/> belong to?</summary>
    private static int PageAt(List<(int Offset, int Page)> pageStarts, int offset)
    {
        int lo = 0, hi = pageStarts.Count - 1, answer = 0;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (pageStarts[mid].Offset <= offset) { answer = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return pageStarts[answer].Page;
    }

    private static int SkipWhitespace(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        return index;
    }
}
