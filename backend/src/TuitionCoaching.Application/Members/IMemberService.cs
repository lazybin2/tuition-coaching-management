using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Members;

public interface IMemberService
{
    Task<Result<PagedResult<MemberDto>>> ListAsync(MemberListQuery query, CancellationToken ct);

    // Exact email only. Shows a result only for verified, active Teacher or Coaching Owner accounts.
    Task<Result<MemberSearchResult>> SearchAsync(string email, CancellationToken ct);

    Task<Result<MemberDto>> AddAsync(AddMemberRequest request, CancellationToken ct);
    Task<Result<MemberDto>> UpdateAsync(Guid membershipId, UpdateMemberRequest request, CancellationToken ct);
}