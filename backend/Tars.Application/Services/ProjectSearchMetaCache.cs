using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;

namespace Tars.Application.Services;

public sealed class ProjectSearchMeta
{
    public required bool HasChunks { get; init; }
    public required IReadOnlyDictionary<string, int> Vocabulary { get; init; }
    public required IReadOnlyList<DocumentMatcher.Doc> Documents { get; init; }
    public required IReadOnlySet<string> ModuleTitleTerms { get; init; }
    public required int TitleCount { get; init; }
    public required IReadOnlyDictionary<string, int> TitleDf { get; init; }
    public required IReadOnlyDictionary<(string? DocumentName, string? SectionTitle), HashSet<string>> SectionTitleTerms { get; init; }
}

public sealed record ModuleSearchVocab(bool HasChunks, IReadOnlyDictionary<string, int> Vocabulary);

public sealed partial class ProjectSearchMetaCache(IModuleRepository modules) : IProjectSearchMetaCache
{
    private readonly ConcurrentDictionary<int, ProjectSearchMeta> _projects = new();
    private readonly ConcurrentDictionary<int, ModuleSearchVocab> _modules = new();
    private readonly ConcurrentDictionary<int, int> _moduleToProject = new();
    private readonly ConcurrentDictionary<int, long> _projectVersions = new();
    private readonly ConcurrentDictionary<int, long> _moduleVersions = new();

    public async Task<ProjectSearchMeta> GetProjectMetaAsync(int projectId, CancellationToken ct = default)
    {
        if (_projects.TryGetValue(projectId, out var cached)) return cached;

        var version = _projectVersions.GetOrAdd(projectId, 0);
        var rows = await modules.GetProjectMetadataForSearchAsync(projectId);
        ct.ThrowIfCancellationRequested();

        var sectionTitleTerms = new Dictionary<(string? DocumentName, string? SectionTitle), HashSet<string>>();
        var docs = new List<DocumentMatcher.Doc>();
        var seenDocs = new HashSet<(int ModuleId, string ModuleName, string FileName)>();
        var moduleTerms = new HashSet<string>(StringComparer.Ordinal);
        var seenModules = new HashSet<int>();

        foreach (var r in rows)
        {
            _moduleToProject[r.ModuleId] = projectId;
            if (seenModules.Add(r.ModuleId))
                foreach (var t in TitleTerms(r.ModuleName)) moduleTerms.Add(t);

            if (!string.IsNullOrWhiteSpace(r.DocumentName) && seenDocs.Add((r.ModuleId, r.ModuleName, r.DocumentName)))
                docs.Add(new DocumentMatcher.Doc(r.ModuleId, r.ModuleName, r.DocumentName));

            var key = (r.DocumentName, r.SectionTitle);
            if (!sectionTitleTerms.ContainsKey(key))
            {
                var docTitle = string.IsNullOrWhiteSpace(r.DocumentName) ? "" : Path.GetFileNameWithoutExtension(r.DocumentName);
                sectionTitleTerms[key] = TitleTerms($"{docTitle} {r.SectionTitle}").ToHashSet(StringComparer.Ordinal);
            }
        }

        var titleDf = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var terms in sectionTitleTerms.Values)
            foreach (var w in terms)
                titleDf[w] = titleDf.GetValueOrDefault(w) + 1;

        var vocab = QuerySpelling.Vocabulary(rows.SelectMany(r => new[] { r.ModuleName, r.SectionTitle, r.ChunkText }));
        var meta = new ProjectSearchMeta
        {
            HasChunks = rows.Count > 0,
            Vocabulary = vocab,
            Documents = docs,
            ModuleTitleTerms = moduleTerms,
            TitleCount = sectionTitleTerms.Count,
            TitleDf = titleDf,
            SectionTitleTerms = sectionTitleTerms
        };

        if (_projectVersions.GetOrAdd(projectId, 0) == version)
            _projects[projectId] = meta;
        return meta;
    }

    public async Task<ModuleSearchVocab> GetModuleVocabularyAsync(int moduleId, CancellationToken ct = default)
    {
        if (_modules.TryGetValue(moduleId, out var cached)) return cached;

        var version = _moduleVersions.GetOrAdd(moduleId, 0);
        var rows = await modules.GetModuleVocabularyRowsAsync(moduleId);
        ct.ThrowIfCancellationRequested();

        var vocab = QuerySpelling.Vocabulary(rows.SelectMany(r => new[] { r.SectionTitle, r.ChunkText }));
        var entry = new ModuleSearchVocab(rows.Count > 0, vocab);
        if (_moduleVersions.GetOrAdd(moduleId, 0) == version)
            _modules[moduleId] = entry;
        return entry;
    }

    public void InvalidateProject(int projectId)
    {
        _projectVersions.AddOrUpdate(projectId, 1, (_, v) => v + 1);
        _projects.TryRemove(projectId, out _);
        foreach (var kv in _moduleToProject)
        {
            if (kv.Value == projectId)
            {
                _moduleVersions.AddOrUpdate(kv.Key, 1, (_, v) => v + 1);
                _modules.TryRemove(kv.Key, out _);
            }
        }
    }

    public void InvalidateModule(int moduleId, int? projectId = null)
    {
        _moduleVersions.AddOrUpdate(moduleId, 1, (_, v) => v + 1);
        _modules.TryRemove(moduleId, out _);

        if (projectId is int pid)
        {
            _projectVersions.AddOrUpdate(pid, 1, (_, v) => v + 1);
            _projects.TryRemove(pid, out _);
        }
        else if (_moduleToProject.TryGetValue(moduleId, out var mapped))
        {
            _projectVersions.AddOrUpdate(mapped, 1, (_, v) => v + 1);
            _projects.TryRemove(mapped, out _);
        }
    }

    public void Clear()
    {
        // Through InvalidateProject, so a load already running does not store rows of the old database.
        foreach (var id in _projectVersions.Keys) InvalidateProject(id);
        foreach (var id in _moduleVersions.Keys) InvalidateModule(id);
        _moduleToProject.Clear();
    }

    private static readonly HashSet<string> TitleStopWords =
    [
        "what", "which", "who", "whom", "why", "when", "where", "how", "can", "could", "should", "would", "will", "does", "did", "the",
        "and", "for", "with", "from", "this", "that", "these", "those", "into", "onto", "your", "you", "are", "was", "were", "has",
        "have", "had", "its", "there", "their", "they", "them", "about", "any", "all", "not", "get", "use", "need", "want", "give", "tell"
    ];

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex AlphaNum();

    public static List<string> TitleTerms(string? text) =>
        AlphaNum().Matches((text ?? "").ToLowerInvariant()).Select(m => m.Value)
            .Where(w => w.Length >= 3 && !TitleStopWords.Contains(w)).Select(w => w.Length > 5 ? w[..5] : w).Distinct().ToList();

    public static Func<string?, string?, double> TitleBonusFor(ProjectSearchMeta meta, string question, double weight)
    {
        var words = TitleTerms(question);
        if (words.Count == 0 || weight <= 0 || meta.TitleCount == 0) return (_, _) => 0;
        var idf = words.ToDictionary(w => w, w => Math.Log((meta.TitleCount + 1.0) / (meta.TitleDf.GetValueOrDefault(w) + 0.5)));
        var total = idf.Values.Sum();
        if (total <= 0) return (_, _) => 0;
        return (docName, sectionTitle) =>
        {
            if (!meta.SectionTitleTerms.TryGetValue((docName, sectionTitle), out var terms)) return 0;
            return weight * words.Where(terms.Contains).Sum(w => idf[w]) / total;
        };
    }
}
