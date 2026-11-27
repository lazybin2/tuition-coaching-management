using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Users;

public interface IUserService
{
    Task<Result<PagedResult<UserDto>>> ListAsync(UserListQuery query, CancellationToken ct);
    Task<Result<UserWithPasswordResponse>> CreateAsync(CreateUserRequest request, CancellationToken ct);
    Task<Result<UserDto>> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken ct);
    Task<Result<UserWithPasswordResponse>> ResetPasswordAsync(Guid id, CancellationToken ct);
}