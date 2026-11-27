using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Enrollments;

public interface IEnrollmentService
{
    Task<Result<EnrollmentDto>> EnrollAsync(EnrollRequest request, CancellationToken ct);
    Task<Result<EnrollmentDto>> UpdateAsync(Guid id, UpdateEnrollmentRequest request, CancellationToken ct);
    Task<Result<EnrollmentDto>> DeactivateAsync(Guid id, CancellationToken ct);
    Task<Result<PagedResult<EnrollmentDto>>> ListByBatchAsync(Guid batchId, EnrollmentListQuery query, CancellationToken ct);
}