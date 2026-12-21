using Tars.Application.DTOs.Chat;

namespace Tars.Application.Interfaces.Services;

public interface IElevenLabsClient
{
    /// <summary>Text-to-speech with character timestamps using the given key. Throws DomainException(502) when ElevenLabs fails.</summary>
    Task<SpeechWithTimestamps> SynthesizeAsync(string text, string apiKey, CancellationToken ct = default);
}
