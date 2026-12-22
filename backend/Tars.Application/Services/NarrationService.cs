using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tars.Application.Common;
using Tars.Application.DTOs.Chat;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Common;
using Tars.Domain.Exceptions;

namespace Tars.Application.Services;

/// <summary>Reads a stored grounded answer aloud via ElevenLabs and times each step's images to the voice.</summary>
public sealed class NarrationService(
    IChatHistoryRepository history,
    IElevenLabsClient tts,
    IVoiceSettingsService voice,
    IOptions<ElevenLabsOptions> options,
    ILogger<NarrationService> log) : INarrationService
{
    // Rough speaking rate, only used when the provider returns no character timings.
    private const double FallbackCharsPerSecond = 15;
    private const int CacheLimit = 100;

    // shortcut: in-memory cache, lost on restart and per API instance; persist MP3s to Storage if credits matter.
    private readonly ConcurrentDictionary<long, NarrationDto> _cache = new();

    public void ClearCache() => _cache.Clear();

    public async Task<bool> IsEnabledAsync(CancellationToken ct = default) => (await voice.GetRuntimeAsync(ct)).HasApiKey;

    public async Task<NarrationDto> NarrateAsync(Guid sessionId, long messageId, CancellationToken ct = default)
    {
        var runtime = await voice.GetRuntimeAsync(ct);
        if (!runtime.HasApiKey)
            throw new DomainException("Voice is not configured. Add an ElevenLabs API key in AI Settings (or ELEVENLABS_API_KEY in .env).", 503);
        if (_cache.TryGetValue(messageId, out var cached)) return cached;

        var msg = (await history.GetMessagesAsync(sessionId)).FirstOrDefault(m => m.MessageId == messageId)
            ?? throw new NotFoundException($"Message {messageId} was not found in chat session {sessionId}.");
        if (msg.Role != "assistant" || msg.InScope != true)
            throw new DomainException("Only grounded assistant answers can be narrated.");

        var steps = Deserialize<string>(msg.StepsJson);
        var images = Deserialize<StoredChatImageRef>(msg.ImagesJson);
        var script = NarrationScript.Build(msg.Content, steps, Math.Max(200, options.Value.MaxCharacters));
        if (script.Parts.Count == 0)
            throw new DomainException("This answer has no text to read aloud.");

        var speech = await tts.SynthesizeAsync(script.Script, runtime.ApiKey, ct);
        var segments = BuildSegments(script, speech, images, steps.Count, out var duration);
        var dto = new NarrationDto(messageId, speech.AudioBase64, speech.ContentType, duration, segments);

        if (_cache.Count >= CacheLimit) _cache.Clear();
        _cache[messageId] = dto;
        log.LogInformation("Narrated message {Message}: {Chars} chars, {Segments} segments, {Duration:0.0}s", messageId, script.Script.Length, segments.Count, duration);
        return dto;
    }

    /// <summary>Maps each script part to audio time using the character timings (or an even estimate without them).</summary>
    public static IReadOnlyList<NarrationSegmentDto> BuildSegments(
        NarrationScriptResult script,
        SpeechWithTimestamps speech,
        IReadOnlyList<StoredChatImageRef> images,
        int stepCount,
        out double durationSec)
    {
        var starts = speech.CharacterStartSeconds;
        var ends = speech.CharacterEndSeconds;
        var aligned = starts is not null && ends is not null && starts.Count == script.Script.Length && ends.Count == starts.Count && starts.Count > 0;

        durationSec = ends is { Count: > 0 } ? ends[^1] : script.Script.Length / FallbackCharsPerSecond;
        var total = durationSec;
        double Proportional(int charIndex) => Math.Round(total * charIndex / Math.Max(1, script.Script.Length), 3);

        bool IsIntroImage(StoredChatImageRef img) => img.StepNumber is not int n || n < 1 || n > stepCount;

        return script.Parts.Select((p, i) =>
        {
            var last = p.Start + p.Length - 1;
            var start = aligned ? starts![p.Start] : Proportional(p.Start);
            var end = aligned ? ends![last] : Proportional(last + 1);
            var ids = images
                // images without a (kept) step go to the first segment, even when the answer has no intro text
                .Where(img => (p.StepNumber > 0 && img.StepNumber == p.StepNumber) || (i == 0 && IsIntroImage(img)))
                .Select(img => img.ImageId)
                .ToList();
            return new NarrationSegmentDto(i, p.StepNumber, p.Text, Math.Round(start, 3), Math.Round(end, 3), ids);
        }).ToList();
    }

    private static List<T> Deserialize<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<T>>(json, JsonDefaults.Web) ?? []; }
        catch (JsonException) { return []; }
    }
}
