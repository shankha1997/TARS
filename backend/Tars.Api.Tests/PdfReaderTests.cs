
using Tars.Application.DTOs.Chat;
using Tars.Application.DTOs.Documents;
using Tars.Application.DTOs.Settings;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Application.Services;
using Tars.Domain.Catalog;
using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Enums;
using Tars.Domain.Exceptions;
using Tars.Infrastructure.DocumentProcessing.Brd;
using Tars.Infrastructure.External.Gemini;
using Tars.Infrastructure.External.Supabase;
using Tars.Infrastructure.Persistence;
using Tars.Infrastructure.Security;
namespace Tars.Api.Tests;

/// PDF helpers from spec docs/sdd/specs/knowledge-accuracy.md AC-7, AC-7b, AC-7d (moved from the scratch harness).
public class PdfReaderTests
{
    private static PdfLine L(bool brk, double fs, params (string t, double l, double r)[] cells)
    {
        var cs = cells.Select(c => new PdfCell(c.t, c.l, c.r)).ToList();
        return new PdfLine(string.Join(" | ", cs.Select(c => c.Text)), fs, false, cs.Count > 1, brk, cs.Min(c => c.Left), cs.Max(c => c.Right), cs);
    }

    private static PdfLine T(string text, double fs, bool bold, bool brk, double left)
    {
        var right = left + text.Length * fs * 0.5;
        return new PdfLine(text, fs, bold, false, brk, left, right, [new PdfCell(text, left, right)]);
    }

    private static bool Heading(List<PdfLine> lines, int i) => PdfBrdReader.IsHeadingAt(lines, i, 9, PdfBrdReader.LeftMargin(lines), 595, out _);

    [Fact]
    public void A_wrapped_table_row_becomes_one_row()
    {
        var merged = PdfBrdReader.MergeWrappedTableRows([
            L(true, 8, ("NO", 50, 70), ("Exactly 1", 120, 160), ("Not", 200, 215), ("Hidden, saved as", 260, 330), ("The one store", 380, 450)),
            L(false, 8, ("MANPOWER", 50, 95), ("required", 200, 235), ("none", 260, 280))]);
        Assert.Equal("NO MANPOWER | Exactly 1 | Not required | Hidden, saved as none | The one store", Assert.Single(merged).Text);
    }

    [Fact]
    public void A_vertically_centred_header_becomes_one_row()
    {
        var merged = PdfBrdReader.MergeWrappedTableRows([
            L(true, 8, ("Manpower", 50, 90), ("Stores", 120, 150)),
            L(false, 8, ("Designation", 200, 240), ("Position", 260, 300), ("Base location", 380, 430)),
            L(false, 8, ("type", 50, 70), ("required", 120, 155))]);
        Assert.Equal("Manpower type | Stores required | Designation | Position | Base location", Assert.Single(merged).Text);
    }

    [Fact]
    public void Separate_rows_of_a_tight_sparse_table_are_not_merged() =>
        Assert.Equal(3, PdfBrdReader.MergeWrappedTableRows([
            L(true, 8, ("Field", 50, 80), ("Type", 150, 175), ("Notes", 250, 280)),
            L(false, 8, ("Name", 50, 78), ("Text", 150, 172)),
            L(false, 8, ("Age", 50, 70), ("Number", 150, 190))]).Count);

    [Fact]
    public void A_heading_right_above_a_table_stays_a_heading()
    {
        var merged = PdfBrdReader.MergeWrappedTableRows([
            L(true, 11, ("FR-E1 Emails sent", 50, 140)),
            L(false, 8, ("Event", 50, 80), ("Template", 150, 200), ("Sent to", 400, 440))]);
        Assert.Equal("FR-E1 Emails sent", merged[0].Text);
        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void A_wrapping_bold_lede_is_not_a_heading()
    {
        var lines = new List<PdfLine>
        {
            T("14 Status lifecycle", 15, true, true, 50),
            T("A requisition has four statuses: SUBMITTED, PARTIALLY APPROVED, APPROVED and REJECTED; Synced is", 11, true, true, 50),
            T("a separate Yes/No flag that only turns Yes after APPROVED.", 11, true, true, 50)
        };
        Assert.True(Heading(lines, 0));
        Assert.False(Heading(lines, 1));
    }

    [Fact]
    public void A_numbered_heading_before_a_lowercase_bullet_stays_a_heading() =>
        Assert.True(Heading([T("3.2 Validations", 12, true, true, 50), T("• employee id must be unique", 9, false, false, 60)], 0));

    [Fact]
    public void A_short_bold_line_away_from_the_margin_is_not_a_heading() =>
        Assert.False(Heading([T("Body paragraph line that starts at the margin of the page.", 9, false, true, 50), T("Oracle", 9, true, true, 400),
                              T("Next body line at the margin, long enough to count.", 9, false, true, 50)], 1));

    [Fact]
    public void Sub_headings_get_their_numbered_parent()
    {
        var p = new SectionPath();
        var t = new[] { "Territory Requisition", "06 Procedure 2 — Raise a new territory requisition", "C. Territory details section", "3 Leave rules", "3.2 Leave balance" }
            .Select(p.Next).ToList();
        Assert.Equal("Territory Requisition", t[0]);
        Assert.Equal("06 Procedure 2 — Raise a new territory requisition › C. Territory details section", t[2]);
        Assert.Equal("3 Leave rules › 3.2 Leave balance", t[4]);
    }
}
