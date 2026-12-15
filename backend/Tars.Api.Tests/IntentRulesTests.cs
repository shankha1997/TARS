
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

/// Spec docs/sdd/specs/assistant-intents-and-documents.md AC-1/AC-2 (deterministic half; the model classifies the rest).
public class IntentRulesTests
{
    [Theory]
    [InlineData("Can you create a cluster?")]
    [InlineData("Create a new cluster for me.")]
    [InlineData("Please add a new store.")]
    [InlineData("Create a cluster for the North region.")]
    [InlineData("Could you please approve TERR-108-00007")]
    [InlineData("I want you to submit my requisition")]
    public void Requests_to_act_are_actions(string m) => Assert.True(IntentRules.LooksLikeActionRequest(m));

    [Theory]
    [InlineData("How do I create a cluster?")]
    [InlineData("Show me the steps to create a cluster.")]
    [InlineData("What is a cluster?")]
    [InlineData("Can I delete a cluster?")]
    [InlineData("Give me the SOP of cluster.")]
    [InlineData("Who approves a territory requisition?")]
    [InlineData("Create a cluster — which fields are required?")]
    public void Questions_are_not_actions(string m) => Assert.False(IntentRules.LooksLikeActionRequest(m));

    [Theory]
    [InlineData("Did you create the cluster?")]
    [InlineData("Have you approved it?")]
    [InlineData("Is the cluster created?")]
    public void Status_questions_are_detected(string m) => Assert.True(IntentRules.LooksLikeActionStatus(m));

    [Theory]
    [InlineData("Did the requisition get approved by HO?")]
    [InlineData("How do I check if it was approved?")]
    public void Process_questions_are_not_status_questions(string m) => Assert.False(IntentRules.LooksLikeActionStatus(m));
}
