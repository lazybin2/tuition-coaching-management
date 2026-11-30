using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Accounts;

public interface IAccountService
{
    Task<Result<ProfileDto>> GetProfileAsync(CancellationToken ct);
    Task<Result<ProfileDto>> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken ct);

    // Allowed once. After it succeeds, call /api/auth/refresh to get a token with the new role.
    Task<Result<ProfileDto>> SelectRoleAsync(SelectRoleRequest request, CancellationToken ct);

    Task<Result<IReadOnlyList<WorkspaceDto>>> ListWorkspacesAsync(CancellationToken ct);
    Task<Result<WorkspaceDto>> CreateWorkspaceAsync(CreateWorkspaceRequest request, CancellationToken ct);
}