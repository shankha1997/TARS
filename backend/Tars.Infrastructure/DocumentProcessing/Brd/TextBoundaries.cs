using System.Buffers;
using System.Globalization;

using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.DocumentProcessing.Brd;

/// <summary>
/// Finds safe places to cut text. A position p always means "cut BEFORE text[p]".
/// Ported from D:\Reader (StorybookAgent.Application/Text/TextBoundaries.cs).
/// </summary>
public static class TextBoundaries
{
    // Latin . ! ? | Hindi/Bengali danda । and double danda ॥ | ellipsis | CJK 。 | Arabic ؟ | Urdu ۔
    private static readonly SearchValues<char> SentenceEnders = SearchValues.Create(".!?।॥…。؟۔");
    private static readonly SearchValues<char> Closers = SearchValues.Create("\"'”’»)]");

    /// <summary>
    /// Best cut in (minEnd, maxEnd]: paragraph break, then sentence end, then line break, then whitespace,
    /// and only as a last resort a grapheme-cluster boundary. Always returns a value greater than <paramref name="start"/>.
    /// </summary>
    public static int FindBreak(string text, int start, int minEnd, int maxEnd)
    {
        if (maxEnd >= text.Length) return text.Length;

        minEnd = Math.Clamp(minEnd, start, maxEnd);
        int sentence = -1, line = -1, space = -1;

        for (var p = maxEnd; p > minEnd; p--)
        {
            var prev = text[p - 1];
            if (prev == '\n' && p >= 2 && text[p - 2] == '\n') return p;      // paragraph break: can't do better
            if (sentence < 0 && char.IsWhiteSpace(text[p]) && IsSentenceEnd(text, p - 1)) sentence = p;
            if (line < 0 && prev == '\n') line = p;
            if (space < 0 && char.IsWhiteSpace(prev)) space = p;
        }

        if (sentence > 0) return sentence;
        if (line > 0) return line;
        if (space > 0) return space;

        var snapped = SnapBackToGrapheme(text, start, maxEnd);
        return snapped > start ? snapped : start + StringInfo.GetNextTextElementLength(text.AsSpan(start));
    }

    /// <summary>Start of the next chunk: ~<paramref name="overlap"/> chars back, snapped forward to a word start. Always in (previousStart, end].</summary>
    public static int NextChunkStart(string text, int previousStart, int end, int overlap)
    {
        var candidate = Math.Max(previousStart + 1, end - overlap);
        for (var p = candidate; p < end; p++)
            if (char.IsWhiteSpace(text[p - 1]) && !char.IsWhiteSpace(text[p])) return p;

        var snapped = SnapBackToGrapheme(text, previousStart, candidate);
        if (snapped < candidate) snapped += StringInfo.GetNextTextElementLength(text.AsSpan(snapped));
        return snapped > previousStart && snapped <= end ? snapped : end;
    }

    /// <summary>Largest grapheme-cluster boundary ≤ target (UAX #29), so a conjunct or vowel sign is never split.</summary>
    public static int SnapBackToGrapheme(string text, int from, int target)
    {
        var pos = from;
        while (pos < text.Length)
        {
            var len = StringInfo.GetNextTextElementLength(text.AsSpan(pos));
            if (pos + len > target) break;
            pos += len;
        }
        return pos;
    }

    private static bool IsSentenceEnd(string text, int index)
    {
        var c = text[index];
        if (Closers.Contains(c) && index > 0) c = text[index - 1];
        return SentenceEnders.Contains(c);
    }
}
