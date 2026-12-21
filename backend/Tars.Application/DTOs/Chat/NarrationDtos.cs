using System.ComponentModel.DataAnnotations;

namespace Tars.Application.DTOs.Chat;

public sealed class NarrationRequestDto
{
    [Required] public Guid SessionId { get; set; }
    [Range(1, long.MaxValue)] public long MessageId { get; set; }
}

/// <summary>A spoken part: intro (StepNumber 0) or a step, timed against the audio, with that step's images.</summary>
public sealed record NarrationSegmentDto(
    int Index,
    int StepNumber,
    string Text,
    double StartSec,
    double EndSec,
    IReadOnlyList<int> ImageIds);

public sealed record NarrationDto(
    long MessageId,
    string AudioBase64,
    string ContentType,
    double DurationSec,
    IReadOnlyList<NarrationSegmentDto> Segments);

/// <summary>Audio plus per-character timings for the exact text that was sent (null when the provider gave none).</summary>
public sealed record SpeechWithTimestamps(
    string AudioBase64,
    string ContentType,
    IReadOnlyList<double>? CharacterStartSeconds,
    IReadOnlyList<double>? CharacterEndSeconds);
