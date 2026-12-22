using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tars.Application.DTOs.Chat;
using Tars.Application.DTOs.Settings;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Application.Services;
using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;
using Tars.Infrastructure.External.ElevenLabs;
using Xunit;

namespace Tars.Api.Tests;

public sealed class NarrationTests
{
    private static readonly string[] Steps =
    [
        "[Variant A - HR SPOC On-roll: Raising the Request] 1. Click the **gear** icon.",
        "[Variant A - HR SPOC On-roll: Raising the Request] 2. Click `Add New`",
        "[Variant B - Depot Manager] 3. Approve the request [1]."
    ];

    [Fact]
    public void Script_reads_intro_then_steps_and_names_each_new_variant_once()
    {
        var s = NarrationScript.Build("## Overview\nDepartment transfer **moves** an associate [S1].", Steps, 5000);

        Assert.Equal(
            "Overview. Department transfer moves an associate.\n\n" +
            "Variant A - HR SPOC On-roll: Raising the Request. Step 1. Click the gear icon.\n\n" +
            "Step 2. Click Add New.\n\n" +
            "Variant B - Depot Manager. Step 3. Approve the request.",
            s.Script);
        Assert.Equal([0, 1, 2, 3], s.Parts.Select(p => p.StepNumber));
        Assert.All(s.Parts, p => Assert.Equal(p.Text, s.Script.Substring(p.Start, p.Length)));
    }

    [Fact]
    public void Script_cap_shortens_the_intro_at_a_sentence_and_drops_steps_that_do_not_fit()
    {
        var intro = string.Join(" ", Enumerable.Repeat("This sentence is ten words long for the cap test.", 30));
        var s = NarrationScript.Build(intro, Steps, 300);

        Assert.True(s.Script.Length <= 300);
        Assert.EndsWith(".", s.Script);
        Assert.Single(s.Parts);

        var withRoom = NarrationScript.Build("Short intro.", Steps, 110);
        Assert.Equal([0, 1], withRoom.Parts.Select(p => p.StepNumber));
    }

    [Fact]
    public void Segments_use_character_timestamps_and_attach_step_images()
    {
        var script = NarrationScript.Build("Intro.", ["1. First.", "2. Second."], 5000);
        var n = script.Script.Length;
        var starts = Enumerable.Range(0, n).Select(i => i * 0.1).ToList();
        var ends = Enumerable.Range(0, n).Select(i => i * 0.1 + 0.1).ToList();
        var images = new List<StoredChatImageRef>
        {
            new(10, 1, "gallery", "a.docx", 1, null, null),
            new(11, 1, "step 2", "a.docx", 1, null, 2),
            new(12, 1, "stale step", "a.docx", 1, null, 9)
        };

        var segs = NarrationService.BuildSegments(script, new SpeechWithTimestamps("AAA", "audio/mpeg", starts, ends), images, 2, out var duration);

        Assert.Equal(Math.Round(n * 0.1, 3), Math.Round(duration, 3));
        Assert.Equal(3, segs.Count);
        Assert.Equal(0, segs[0].StartSec);
        Assert.Equal(Math.Round(script.Parts[1].Start * 0.1, 3), segs[1].StartSec);
        Assert.Equal([10, 12], segs[0].ImageIds);
        Assert.Empty(segs[1].ImageIds);
        Assert.Equal([11], segs[2].ImageIds);
    }

    [Fact]
    public void Segments_fall_back_to_an_even_split_without_timestamps()
    {
        var script = NarrationScript.Build("Intro text here.", ["1. Step one."], 5000);
        var segs = NarrationService.BuildSegments(script, new SpeechWithTimestamps("AAA", "audio/mpeg", null, null), [], 1, out var duration);

        Assert.True(duration > 0);
        Assert.Equal(0, segs[0].StartSec);
        Assert.True(segs[1].StartSec > segs[0].EndSec - 0.001);
        Assert.Equal(Math.Round(duration, 3), segs[1].EndSec);
    }

    [Fact]
    public async Task Narrate_without_a_key_is_503()
    {
        var svc = Service(new StubTts(), out _, key: "");
        var ex = await Assert.ThrowsAsync<DomainException>(() => svc.NarrateAsync(Guid.NewGuid(), 1));
        Assert.Equal(503, ex.StatusCode);
    }

    [Fact]
    public async Task Narrate_refuses_out_of_scope_answers_and_unknown_messages()
    {
        var svc = Service(new StubTts(), out var sessionId);
        Assert.Equal(400, (await Assert.ThrowsAsync<DomainException>(() => svc.NarrateAsync(sessionId, 2))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<NotFoundException>(() => svc.NarrateAsync(sessionId, 99))).StatusCode);
    }

    [Fact]
    public async Task Narrate_caches_per_message()
    {
        var tts = new StubTts();
        var svc = Service(tts, out var sessionId);

        var first = await svc.NarrateAsync(sessionId, 1);
        var second = await svc.NarrateAsync(sessionId, 1);

        Assert.Same(first, second);
        Assert.Equal(1, tts.Calls);
        Assert.Equal(2, first.Segments.Count);
        Assert.Equal([5], first.Segments[1].ImageIds);
    }

    [Theory]
    [InlineData("{\"detail\":{\"status\":\"invalid_api_key\",\"message\":\"Invalid API key\"}}", "Invalid API key")]
    [InlineData("{\"detail\":\"quota exceeded\"}", "quota exceeded")]
    [InlineData("oops", "oops")]
    public void ElevenLabs_error_detail_is_extracted(string body, string expected) =>
        Assert.Equal(expected, ElevenLabsClient.ErrorDetail(body));

    private static NarrationService Service(StubTts tts, out Guid sessionId, string key = "sk_test")
    {
        sessionId = Guid.NewGuid();
        var repo = new StubHistory(sessionId);
        return new NarrationService(repo, tts, new StubVoice(key), Options.Create(new ElevenLabsOptions()), NullLogger<NarrationService>.Instance);
    }

    private sealed class StubVoice(string key) : IVoiceSettingsService
    {
        public Task<VoiceRuntimeConfig> GetRuntimeAsync(CancellationToken ct = default) =>
            Task.FromResult(new VoiceRuntimeConfig(key, key.Length > 0 ? "env" : null, null, false, null, false));
        public Task<VoiceSettingsDto> GetSettingsAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<VoiceSettingsDto> SaveSettingsAsync(VoiceSettingsUpdateDto dto, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<VoiceKeyValidationResultDto> ValidateKeyAsync(string? candidateKey, CancellationToken ct = default) => throw new NotSupportedException();
        public void InvalidateCache() { }
    }

    private sealed class StubTts : IElevenLabsClient
    {
        public int Calls { get; private set; }

        public Task<SpeechWithTimestamps> SynthesizeAsync(string text, string apiKey, CancellationToken ct = default)
        {
            Calls++;
            var times = Enumerable.Range(0, text.Length).Select(i => i * 0.05).ToList();
            return Task.FromResult(new SpeechWithTimestamps("AAA", "audio/mpeg", times, times.Select(t => t + 0.05).ToList()));
        }
    }

    private sealed class StubHistory(Guid sessionId) : IChatHistoryRepository
    {
        public Task<List<ChatMessage>> GetMessagesAsync(Guid id) => Task.FromResult(id != sessionId ? [] : new List<ChatMessage>
        {
            new()
            {
                MessageId = 1, SessionId = sessionId, Role = "assistant", InScope = true, Content = "How to raise it.",
                StepsJson = JsonSerializer.Serialize(new[] { "1. Click Add New." }),
                ImagesJson = JsonSerializer.Serialize(new[] { new StoredChatImageRef(5, 1, "form", "a.docx", 1, null, 1) })
            },
            new() { MessageId = 2, SessionId = sessionId, Role = "assistant", InScope = false, Content = "Refused." }
        });

        public Task<ChatSession?> GetSessionAsync(Guid id) => throw new NotSupportedException();
        public Task<(Guid SessionId, long AssistantMessageId)> SaveExchangeAsync(Guid? requestedSessionId, int projectId, int? moduleId, string source, string modelUsed, string analysisMode, string userQuestion, string assistantContent, string? stepsJson, string? imagesJson, string? sourcesJson, string? documentsJson, bool inScope, string reason, double? topScore, int promptTokens, int outputTokens, int totalTokens, int latencyMs) => throw new NotSupportedException();
        public Task<ChatSessionPageDto> ListSessionsAsync(int? projectId, string? search, string? source, int page, int pageSize) => throw new NotSupportedException();
        public Task<ChatSessionSummaryDto?> GetSessionSummaryAsync(Guid id) => throw new NotSupportedException();
        public Task<bool> RenameAsync(Guid id, string title) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id) => throw new NotSupportedException();
        public Task<int> ClearAsync(int? projectId) => throw new NotSupportedException();
    }
}
