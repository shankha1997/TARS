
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

/// Spec docs/sdd/specs/assistant-intents-and-documents.md AC-6.
public class DocumentLinkTests
{
    private readonly DocumentLinkService _links = new("test-secret-that-is-long-enough-123456", "http://localhost:5055/");
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_fresh_link_opens_exactly_its_document()
    {
        var token = _links.CreateToken(2, 15, "Cluster Master - SOP.pdf", Now.AddMinutes(15));
        Assert.Equal(TokenCheckStatus.Valid, _links.Verify(token, Now, out var link));
        Assert.Equal((2, 15, "Cluster Master - SOP.pdf"), (link!.ProjectId, link.ModuleId, link.FileName));
    }

    [Fact]
    public void The_url_points_at_the_public_document_route_without_paths()
    {
        var url = _links.CreateUrl(2, 15, "Cluster Master - SOP.pdf", Now.AddMinutes(15));
        Assert.StartsWith("http://localhost:5055/api/v1/documents/", url);
        Assert.DoesNotContain(" ", url);
        Assert.DoesNotContain("SOP.pdf", url);
    }

    [Fact]
    public void An_expired_link_is_reported_as_expired() =>
        Assert.Equal(TokenCheckStatus.Expired, _links.Verify(_links.CreateToken(2, 15, "a.pdf", Now.AddMinutes(-1)), Now, out _));

    [Fact]
    public void A_tampered_link_is_invalid()
    {
        var other = _links.CreateToken(2, 4, "Territory Requisition - BRD.pdf", Now.AddMinutes(15));
        var token = _links.CreateToken(2, 15, "Cluster Master - SOP.pdf", Now.AddMinutes(15));
        var forged = other.Split('.')[0] + "." + token.Split('.')[1];       // someone else's payload with this signature
        Assert.Equal(TokenCheckStatus.Invalid, _links.Verify(forged, Now, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("abc.def")]
    [InlineData("!!!.???")]
    public void Garbage_is_invalid(string token) => Assert.Equal(TokenCheckStatus.Invalid, _links.Verify(token, Now, out _));

    [Fact]
    public void A_link_signed_with_another_secret_is_invalid()
    {
        var token = new DocumentLinkService("another-secret-that-is-long-enough-xyz", "http://x").CreateToken(2, 15, "a.pdf", Now.AddMinutes(5));
        Assert.Equal(TokenCheckStatus.Invalid, _links.Verify(token, Now, out _));
    }

    [Fact]
    public void Image_link_roundtrips_expires_and_rejects_tampering_or_document_tokens()
    {
        var token = _links.CreateImageToken(2, 15, 77, Now.AddMinutes(30));
        Assert.Equal(TokenCheckStatus.Valid, _links.VerifyImageToken(token, Now, out var link));
        Assert.Equal((2, 15, 77), (link!.ProjectId, link.ModuleId, link.ImageId));

        var url = _links.CreateImageUrl(2, 15, 77, Now.AddMinutes(30));
        Assert.StartsWith("http://localhost:5055/api/v1/doc-images/", url);

        // Expired
        var expired = _links.CreateImageToken(2, 15, 77, Now.AddMinutes(-1));
        Assert.Equal(TokenCheckStatus.Expired, _links.VerifyImageToken(expired, Now, out _));

        // Tampered payload
        var other = _links.CreateImageToken(2, 15, 88, Now.AddMinutes(30));
        var forged = other.Split('.')[0] + "." + token.Split('.')[1];
        Assert.Equal(TokenCheckStatus.Invalid, _links.VerifyImageToken(forged, Now, out _));

        // Domain-separated: document tokens are rejected by VerifyImageToken and vice versa
        var docToken = _links.CreateToken(2, 15, "Cluster Master - SOP.pdf", Now.AddMinutes(15));
        Assert.Equal(TokenCheckStatus.Invalid, _links.VerifyImageToken(docToken, Now, out _));
        Assert.Equal(TokenCheckStatus.Invalid, _links.Verify(token, Now, out _));
    }
}
