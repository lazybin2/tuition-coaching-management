using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Accounts;

public interface IStudentAccountService
{
    Task<Result<CreateLoginsResult>> CreateLoginsAsync(Guid studentId, CreateLoginsRequest request, CancellationToken ct);

    // Old report links stop working immediately
    Task<Result<ParentTokenDto>> RegenerateParentTokenAsync(Guid studentId, CancellationToken ct);
}