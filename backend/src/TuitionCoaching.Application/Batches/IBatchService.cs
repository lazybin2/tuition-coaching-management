using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Batches;

public interface IBatchService
{
    Task<Result<PagedResult<BatchDto>>> ListAsync(BatchListQuery query, CancellationToken ct);
    Task<Result<BatchDto>> GetAsync(Guid id, CancellationToken ct);
    Task<Result<BatchDto>> CreateAsync(BatchRequest request, CancellationToken ct);
    Task<Result<BatchDto>> UpdateAsync(Guid id, BatchRequest request, CancellationToken ct);
    Task<Result<BatchDto>> SetActiveAsync(Guid id, bool isActive, CancellationToken ct);
}