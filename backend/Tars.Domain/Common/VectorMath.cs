using System.Text.RegularExpressions;

namespace Tars.Domain.Common;

/// <summary>
/// Deterministic FNV-1a lexical embedding and cosine similarity used for offline fallback and lexical verification.
/// </summary>
public static partial class VectorMath
{
    public const int MockDimensions = 256;

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex AlphaNum();

    private static readonly HashSet<string> Stop =
    [
        "the", "and", "for", "with", "that", "this", "from", "have", "when", "page", "issue",
        "please", "what", "which", "there", "into", "your", "while", "after", "able", "unable",
        "getting", "also", "just", "some", "they", "them"
    ];

    private static IEnumerable<string> Stems(string s) =>
        AlphaNum().Matches(s.ToLowerInvariant()).Select(m => m.Value)
            .Where(w => w.Length >= 3 && !Stop.Contains(w)).Select(w => w.Length > 4 ? w[..4] : w);

    public static float[] MockEmbed(string text)
    {
        var v = new float[MockDimensions];
        foreach (var w in Stems(text))
        {
            uint h = 2166136261;
            foreach (var ch in w) { h ^= ch; h *= 16777619; }
            v[h % MockDimensions] += 1f;
        }
        var norm = (float)Math.Sqrt(v.Sum(x => x * x));
        if (norm > 0) for (var i = 0; i < v.Length; i++) v[i] /= norm;
        return v;
    }

    public static float Cosine(float[] a, float[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) return -1;
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return na == 0 || nb == 0 ? 0 : (float)(dot / (Math.Sqrt(na) * Math.Sqrt(nb)));
    }
}
