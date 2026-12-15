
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

/// Spec docs/sdd/specs/assistant-intents-and-documents.md AC-1, AC-4, AC-5 (deterministic half).
public class DocumentRequestTests
{
    private static readonly List<DocumentMatcher.Doc> Docs =
    [
        new(15, "Cluster Master", "Cluster Master - BRD.pdf"),
        new(15, "Cluster Master", "Cluster Master - SOP.pdf"),
        new(4, "Territory Requisition", "Territory Requisition - BRD.pdf"),
        new(4, "Territory Requisition", "Territory Requisition - SOP.pdf"),
    ];

    [Theory]
    [InlineData("Give me the SOP of cluster.")]
    [InlineData("Give me thw SOp of cluster")]
    [InlineData("Share the Cluster Master PDF.")]
    [InlineData("I need the employee onboarding manual.")]
    [InlineData("Download the transfer process document.")]
    [InlineData("Share the official help document for requisition.")]
    [InlineData("Can you send me the territory requisition BRD?")]
    [InlineData("Where can I download the cluster SOP?")]
    [InlineData("Cluster Master SOP")]
    public void Explicit_document_requests_are_detected(string message) => Assert.True(DocumentMatcher.LooksLikeDocumentRequest(message));

    [Theory]
    [InlineData("Can you create a cluster?")]
    [InlineData("Create a new cluster for me.")]
    [InlineData("How do I create a cluster?")]
    [InlineData("Show me the steps to create a cluster.")]
    [InlineData("What is a cluster?")]
    [InlineData("Did you create the cluster?")]
    [InlineData("Which file types can I attach as a supporting document?")]
    [InlineData("What is the SOP number for Cluster Master?")]
    [InlineData("How do I attach a supporting document?")]
    public void Other_messages_are_not_document_requests(string message) => Assert.False(DocumentMatcher.LooksLikeDocumentRequest(message));

    [Theory]
    [InlineData("Give me the SOP of Cluster Master.", "Cluster Master - SOP.pdf")]
    [InlineData("Give me thw SOp of cluster", "Cluster Master - SOP.pdf")]
    [InlineData("Share the territory requisition BRD", "Territory Requisition - BRD.pdf")]
    [InlineData("I need the help document for requisition.", "Territory Requisition - SOP.pdf")]
    [InlineData("Give me the manual for territory requisition", "Territory Requisition - SOP.pdf")]
    public void One_clear_match_is_picked(string message, string expected)
    {
        var m = DocumentMatcher.Match(message, Docs);
        Assert.Single(m);
        Assert.Equal(expected, m[0].FileName);
    }

    [Fact]
    public void Same_topic_without_type_is_ambiguous() =>
        Assert.Equal(2, DocumentMatcher.Match("Share the Cluster Master PDF.", Docs).Count);

    [Theory]
    [InlineData("Give me the employee onboarding SOP.")]
    [InlineData("Download the transfer process document.")]
    [InlineData("Share the payroll PRD")]
    public void Unknown_documents_match_nothing(string message) => Assert.Empty(DocumentMatcher.Match(message, Docs));

    [Fact]
    public void A_request_without_topic_uses_the_context()
    {
        var m = DocumentMatcher.Match("Give me the SOP", Docs, "How do I create a new cluster?\nDashboard");
        Assert.Equal("Cluster Master - SOP.pdf", Assert.Single(m).FileName);
    }

    [Fact]
    public void A_request_without_topic_or_context_is_not_guessed() =>
        Assert.Empty(DocumentMatcher.Match("Give me the SOP", Docs));
}
