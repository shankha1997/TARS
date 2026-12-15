using Tars.Application.DTOs.Vector;

namespace Tars.Application.Interfaces.Services;

public interface IVectorSyncService
{
    Task<VectorSyncResultDto> SyncAllAsync(CancellationToken ct = default);
    Task<VectorSyncResultDto> SyncProjectAsync(int projectId, CancellationToken ct = default);
}
