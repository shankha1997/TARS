using System.Text.RegularExpressions;

using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.DocumentProcessing.Brd;

/// <summary>
/// Gives a sub-heading its parent: a top-level numbered heading ("06 Procedure 2 — Raise a new territory requisition",
/// "3 Leave rules", "Section 4 …") becomes the parent, and the headings after it without a top-level number
/// ("C. Territory details section", "FR-F1 Form modes", "3.2 Leave balance", "FAQ") are titled "parent › child".
/// Without it a chunk under "C. Territory details section" never mentioned the procedure it belongs to, so "How do I raise a
/// territory requisition?" missed half of the steps (spec knowledge-accuracy.md AC-7d). Headings before the first top-level
/// heading (cover title, "Contents") keep their own title.
/// </summary>
public sealed partial class SectionPath
{
    private string? _parent;

    /// <summary>The title to store for the heading just found.</summary>
    public string Next(string heading)
    {
        if (TopLevel().IsMatch(heading)) { _parent = heading; return heading; }
        return _parent is null ? heading : $"{_parent} › {heading}";
    }

    // "06 Procedure…", "3 Leave rules", "4. Scope", "Section 4", "Chapter 2" — but not "3.2 …" (a sub-section) or "2026 …".
    [GeneratedRegex(@"^(\d{1,2}\.?\s+[^\d\s]|(section|chapter|part)\s+\d{1,2}\b)", RegexOptions.IgnoreCase)]
    private static partial Regex TopLevel();
}
