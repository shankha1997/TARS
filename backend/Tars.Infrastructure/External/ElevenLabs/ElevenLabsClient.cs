using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tars.Application.DTOs.Chat;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.External.ElevenLabs;

/// <summary>ElevenLabs "convert with timestamps": POST /v1/text-to-speech/{voice_id}/with-timestamps.</summary>
public sealed class ElevenLabsClient(
    IHttpClientFactory httpFactory,
    IOptions<ElevenLabsOptions> options,
    ILogger<ElevenLabsClient> log) : IElevenLabsClient
{
    public const string HttpClientName = "ElevenLabs";
    private const string BaseUrl = "https://api.elevenlabs.io";

    public async Task<SpeechWithTimestamps> SynthesizeAsync(string text, string apiKey, CancellationToken ct = default)
    {
        var o = options.Value;
        var url = $"{BaseUrl}/v1/text-to-speech/{Uri.EscapeDataString(o.VoiceId.Trim())}/with-timestamps" +
                  $"?output_format={Uri.EscapeDataString(o.OutputFormat)}";
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new { text, model_id = o.ModelId })
        };
        req.Headers.Add("xi-api-key", apiKey.Trim());

        HttpResponseMessage res;
        try
        {
            res = await httpFactory.CreateClient(HttpClientName).SendAsync(req, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning("ElevenLabs request failed: {Msg}", ex.Message);
            throw new DomainException($"Could not reach ElevenLabs: {ex.Message}", 502);
        }

        using (res)
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                var detail = ErrorDetail(body);
                log.LogWarning("ElevenLabs TTS failed: HTTP {Status} {Detail}", (int)res.StatusCode, detail);
                throw new DomainException($"ElevenLabs returned HTTP {(int)res.StatusCode}: {detail}", 502);
            }

            var parsed = JsonSerializer.Deserialize<TtsResponse>(body);
            if (string.IsNullOrEmpty(parsed?.AudioBase64))
                throw new DomainException("ElevenLabs returned no audio.", 502);

            var contentType = o.OutputFormat.StartsWith("mp3", StringComparison.OrdinalIgnoreCase) ? "audio/mpeg" : "audio/" + o.OutputFormat.Split('_')[0];
            return new SpeechWithTimestamps(parsed.AudioBase64, contentType, parsed.Alignment?.Starts, parsed.Alignment?.Ends);
        }
    }

    /// <summary>ElevenLabs errors look like {"detail":{"status":"…","message":"…"}} or {"detail":"…"}.</summary>
    public static string ErrorDetail(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("detail", out var d))
            {
                var msg = d.ValueKind switch
                {
                    JsonValueKind.String => d.GetString(),
                    JsonValueKind.Object when d.TryGetProperty("message", out var m) => m.GetString(),
                    _ => d.ToString()
                };
                if (!string.IsNullOrWhiteSpace(msg)) return Short(msg);
            }
        }
        catch (JsonException)
        {
        }
        return Short(string.IsNullOrWhiteSpace(body) ? "no details" : body);
    }

    private static string Short(string s) => s.Length <= 240 ? s : s[..240] + "…";

    private sealed record TtsResponse(
        [property: JsonPropertyName("audio_base64")] string? AudioBase64,
        [property: JsonPropertyName("alignment")] TtsAlignment? Alignment);

    private sealed record TtsAlignment(
        [property: JsonPropertyName("character_start_times_seconds")] double[]? Starts,
        [property: JsonPropertyName("character_end_times_seconds")] double[]? Ends);
}
