using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Users;

public record CreateUserRequest(string Name, string Phone, UserRole Role);

public record UpdateUserRequest(string Name, bool IsActive);

public record UserDto(
    Guid Id,
    string Name,
    string Phone,
    UserRole Role,
    bool IsActive,
    bool MustChangePassword,
    DateTime CreatedAt);

// The temporary password is returned only once. It is never stored in plain text.
public record UserWithPasswordResponse(UserDto User, string TemporaryPassword);

public class UserListQuery
{
    public UserRole? Role { get; set; }
    public bool? IsActive { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Phone).Must(PhoneHelper.IsValid).WithMessage("Phone number is not valid.");
        RuleFor(x => x.Role)
            .Must(r => r is UserRole.Teacher or UserRole.Accountant or UserRole.Staff)
            .WithMessage("Role must be Teacher, Accountant or Staff.");
    }
}

public class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
    }
}