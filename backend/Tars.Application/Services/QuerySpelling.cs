using System.Text.RegularExpressions;

namespace Tars.Application.Services;

public static partial class QuerySpelling
{
    private const int MinWordLength = 5;

    [GeneratedRegex(@"[\p{L}\p{M}]+")]
    private static partial Regex Word();

    [GeneratedRegex(@"[\p{L}\p{M}]{2,}(?:-[\p{L}\p{M}]{2,})+")]
    private static partial Regex HyphenatedWord();

    public static Dictionary<string, int> Vocabulary(IEnumerable<string?> texts)
    {
        var vocab = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var text in texts)
        {
            if (string.IsNullOrEmpty(text)) continue;
            foreach (Match m in Word().Matches(text))
            {
                if (m.Length < 3) continue;
                var w = m.Value.ToLowerInvariant();
                vocab[w] = vocab.GetValueOrDefault(w) + 1;
            }
            foreach (Match m in HyphenatedWord().Matches(text))
            {
                var w = m.Value.ToLowerInvariant();
                if (w.Replace("-", "").Length < MinWordLength) continue;
                vocab[w] = vocab.GetValueOrDefault(w) + 1;
            }
        }
        return vocab;
    }

    public static string Correct(string text, IReadOnlyDictionary<string, int> vocab)
    {
        if (string.IsNullOrEmpty(text) || vocab.Count == 0) return text;
        return Word().Replace(text, m =>
        {
            if (m.Length < MinWordLength) return m.Value;
            var w = m.Value.ToLowerInvariant();
            if (vocab.ContainsKey(w)) return m.Value;
            var best = Closest(w, vocab);
            return best is null ? m.Value : MatchCase(m.Value, best);
        });
    }

    private static string? Closest(string word, IReadOnlyDictionary<string, int> vocab)
    {
        var max = word.Length <= 8 ? 1 : 2;
        string? best = null;
        int bestDistance = int.MaxValue, bestCount = 0;
        foreach (var (candidate, count) in vocab)
        {
            int d;
            if (candidate.Contains('-'))
            {
                var flat = candidate.Replace("-", "");
                if (Math.Abs(flat.Length - word.Length) > 1) continue;
                d = Distance(word, flat, 1);
                if (d > 1) continue;
            }
            else
            {
                if (Math.Abs(candidate.Length - word.Length) > max) continue;
                d = Distance(word, candidate, max);
                if (d > max) continue;
            }
            var better = d < bestDistance
                || (d == bestDistance && (count > bestCount || (count == bestCount && string.CompareOrdinal(candidate, best) < 0)));
            if (better) (best, bestDistance, bestCount) = (candidate, d, count);
        }
        return best;
    }

    private static int Distance(string a, string b, int max)
    {
        var prev2 = new int[b.Length + 1];
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            var rowMin = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var v = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, prev2[j - 2] + 1);
                cur[j] = v;
                rowMin = Math.Min(rowMin, v);
            }
            if (rowMin > max) return max + 1;
            (prev2, prev, cur) = (prev, cur, prev2);
        }
        return prev[b.Length];
    }

    private static string MatchCase(string typed, string word)
    {
        if (typed.Length > 1 && typed.All(c => !char.IsLetter(c) || char.IsUpper(c))) return word.ToUpperInvariant();
        return char.IsUpper(typed[0]) ? char.ToUpperInvariant(word[0]) + word[1..] : word;
    }
}
