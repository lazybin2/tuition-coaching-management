using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Fees;

public interface IFeeService
{
    Task<Result<GenerateFeesResult>> GenerateAsync(GenerateFeesRequest request, CancellationToken ct);
    Task<Result<PagedResult<FeeDto>>> ListAsync(FeeListQuery query, CancellationToken ct);
    Task<Result<FeeDetail>> GetAsync(Guid id, CancellationToken ct);
}