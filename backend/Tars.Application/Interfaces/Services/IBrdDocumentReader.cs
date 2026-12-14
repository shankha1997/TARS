using Tars.Domain.Entities;

namespace Tars.Application.Interfaces.Services;

public interface IBrdDocumentReader
{
    Task<BrdReadResult> ReadAsync(string fileName, byte[] data, CancellationToken ct = default, int? projectId = null);
    List<BrdChunk> Chunk(IReadOnlyList<BrdBlock> blocks, IReadOnlyList<BrdImage>? images = null);
}
