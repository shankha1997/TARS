using System.Text.RegularExpressions;
using Tars.Domain.Entities;

namespace Tars.Application.Services;

public static partial class ModuleNameMatcher
{
    private static readonly HashSet<string> Generic =
        ["master", "masters", "screen", "page", "list", "module", "form", "management", "report", "reports", "details", "detail", "setup", "settings", "entry", "view"];

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex Word();

    private static List<string> Words(string? s) => Word().Matches((s ?? "").ToLowerInvariant()).Select(m => m.Value).Where(w => w.Length >= 3).ToList();

    private static bool Same(string a, string b)
    {
        if (a == b || a.TrimEnd('s') == b.TrimEnd('s')) return true;
        if (Math.Min(a.Length, b.Length) < 5 || Math.Abs(a.Length - b.Length) > 1) return false;
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length] <= 1;
    }

    public static ProjectModule? NamedIn(string? text, IReadOnlyList<ProjectModule> modules)
    {
        var words = Words(text);
        if (words.Count == 0) return null;
        var shared = modules.SelectMany(m => Words(m.ModuleName).Distinct()).GroupBy(w => w).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var scored = modules.Select(m =>
        {
            var name = Words(m.ModuleName);
            var distinctive = name.Where(w => !Generic.Contains(w) && !shared.Contains(w)).ToList();
            if (distinctive.Count == 0) return (Module: m, Score: 0.0);
            var hit = distinctive.Count(n => words.Any(w => Same(w, n)));
            return (Module: m, Score: hit == 0 ? 0.0 : hit / (double)distinctive.Count);
        }).Where(x => x.Score > 0).OrderByDescending(x => x.Score).ToList();
        if (scored.Count == 0) return null;
        if (scored.Count > 1 && Math.Abs(scored[0].Score - scored[1].Score) < 1e-9) return null;
        return scored[0].Module;
    }
}
