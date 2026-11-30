using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Members;

public record AddMemberRequest(string Email, UserRole Role);

public record UpdateMemberRequest(UserRole Role, bool IsActive);

public record MemberDto(
    Guid MembershipId,
    Guid UserId,
    string Name,
    string Email,
    UserRole Role,
    bool IsActive,
    DateTime JoinedAt);

// Search shows only the minimum: name and picture. No email, phone or anything else.
public record MemberSearchResult(
    Guid UserId,
    string Name,
    string? PhotoUrl,
    AccountType? AccountType,
    bool AlreadyMember);

public class MemberListQuery
{
    public UserRole? Role { get; set; }
    public bool? IsActive { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public class AddMemberRequestValidator : AbstractValidator<AddMemberRequest>
{
    public AddMemberRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(x => x.Role)
            .Must(r => r is UserRole.Teacher or UserRole.Accountant or UserRole.Staff)
            .WithMessage("Role must be Teacher, Accountant or Staff.");
    }
}

public class UpdateMemberRequestValidator : AbstractValidator<UpdateMemberRequest>
{
    public UpdateMemberRequestValidator()
    {
        RuleFor(x => x.Role)
            .Must(r => r is UserRole.Teacher or UserRole.Accountant or UserRole.Staff)
            .WithMessage("Role must be Teacher, Accountant or Staff.");
    }
}