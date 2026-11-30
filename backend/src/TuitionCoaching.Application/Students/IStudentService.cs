using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Students;

public interface IStudentService
{
    Task<Result<PagedResult<StudentListItem>>> ListAsync(StudentListQuery query, CancellationToken ct);
    Task<Result<StudentDetail>> GetAsync(Guid id, CancellationToken ct);
    Task<Result<StudentListItem>> CreateAsync(StudentRequest request, CancellationToken ct);
    Task<Result<StudentListItem>> UpdateAsync(Guid id, StudentRequest request, CancellationToken ct);
    Task<Result<StudentListItem>> SetActiveAsync(Guid id, bool isActive, CancellationToken ct);
        // Old private report links stop working immediately
    Task<Result<ParentTokenDto>> RegenerateParentTokenAsync(Guid id, CancellationToken ct);
}