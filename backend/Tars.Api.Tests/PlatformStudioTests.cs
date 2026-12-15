using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Tars.Api.Controllers;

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

public class PlatformStudioTests
{
    [Fact]
    public void ProjectKeyService_generates_verifies_and_protects_keys()
    {
        var provider = DataProtectionProvider.Create("SupportAgent");
        var svc = new ProjectKeyService(provider);

        var (plain, hash, prefix, enc) = svc.GenerateKey();

        Assert.StartsWith("tars_pk_", plain);
        Assert.StartsWith("tars_pk_", prefix, StringComparison.Ordinal);
        Assert.True(ProjectKeyService.VerifyHash(plain, hash));
        Assert.False(ProjectKeyService.VerifyHash(plain + "x", hash));
        Assert.Equal(plain, svc.TryDecrypt(enc));
    }

    [Fact]
    public void UsageTrackingService_extracts_usageMetadata_and_tracks_cooldowns()
    {
        var json = JsonNode.Parse("""
            {
              "candidates": [],
              "usageMetadata": {
                "promptTokenCount": 420,
                "candidatesTokenCount": 135,
                "totalTokenCount": 555
              }
            }
            """);

        var (pt, ot, tt) = UsageTrackingService.ExtractUsageMetadata(json);
        Assert.Equal((420, 135, 555), (pt, ot, tt));

        const string model = "gemini-test-cooldown";
        Assert.False(UsageTrackingService.IsInCooldown(model));
        UsageTrackingService.MarkRateLimited(model, TimeSpan.FromSeconds(45));
        Assert.True(UsageTrackingService.IsInCooldown(model));
        Assert.InRange(UsageTrackingService.GetCooldownSecondsRemaining(model), 1, 45);
        UsageTrackingService.ClearCooldown(model);
        Assert.False(UsageTrackingService.IsInCooldown(model));
    }

    [Fact]
    public void ModelCatalog_and_AnalysisModes_return_expected_tier_limits_and_profiles()
    {
        var fast = AnalysisModes.GetProfile(AnalysisModes.Fast);
        var deep = AnalysisModes.GetProfile(AnalysisModes.Deep);
        var strict = AnalysisModes.GetProfile("Precision");

        Assert.Equal("gemini-3.5-flash-lite", fast.DefaultModel);
        Assert.Equal(6, fast.TopK);
        Assert.Equal("gemini-4-hydrogen", deep.DefaultModel);
        Assert.Equal(12, deep.TopK);
        Assert.Equal(AnalysisModes.StrictVisual, strict.Mode);
        Assert.Equal("gemini-4-neon", strict.DefaultModel);

        var freeLimits = ModelCatalog.LimitsFor("gemini-3.8-flash", QuotaTiers.Free, null);
        var paidLimits = ModelCatalog.LimitsFor("gemini-3.8-flash", QuotaTiers.Paid, null);
        Assert.True(paidLimits.Rpd > freeLimits.Rpd);

        var custom = new Dictionary<string, ModelTierLimits>(StringComparer.OrdinalIgnoreCase)
        {
            ["gemini-3.8-flash"] = new(99, 999, 500_000)
        };
        var customLimits = ModelCatalog.LimitsFor("gemini-3.8-flash", QuotaTiers.Custom, custom);
        Assert.Equal((99, 999, 500_000), (customLimits.Rpm, customLimits.Rpd, customLimits.Tpm));
    }

    [Fact]
    public void DocumentsController_enforces_50_file_batch_cap_and_allows_large_batch_form()
    {
        Assert.Equal(50, DocumentsController.MaxBatchFiles);
        Assert.Equal(30_000_000L, DocumentsController.MaxSingleFileBytes);

        var method = typeof(DocumentsController).GetMethod(nameof(DocumentsController.UploadDocumentsBatch));
        Assert.NotNull(method);
        var sizeAttr = method!.GetCustomAttributes(typeof(RequestSizeLimitAttribute), inherit: false).SingleOrDefault() as RequestSizeLimitAttribute;
        var formAttr = method.GetCustomAttributes(typeof(RequestFormLimitsAttribute), inherit: false).SingleOrDefault() as RequestFormLimitsAttribute;
        Assert.NotNull(sizeAttr);
        Assert.NotNull(formAttr);
        Assert.True(formAttr!.MultipartBodyLengthLimit >= DocumentsController.MaxBatchFiles * DocumentsController.MaxSingleFileBytes);
    }
}
