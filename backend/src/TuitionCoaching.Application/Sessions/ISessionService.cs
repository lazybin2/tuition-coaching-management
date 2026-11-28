using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Sessions;

public interface ISessionService
{
    Task<Result<PagedResult<SessionDto>>> ListByBatchAsync(Guid batchId, SessionListQuery query, CancellationToken ct);
    Task<Result<SessionDto>> GetAsync(Guid id, CancellationToken ct);
    Task<Result<SessionDto>> CreateAsync(Guid batchId, SessionRequest request, CancellationToken ct);
    Task<Result<SessionDto>> UpdateAsync(Guid id, SessionRequest request, CancellationToken ct);
}