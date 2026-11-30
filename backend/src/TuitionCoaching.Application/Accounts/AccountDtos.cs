using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Accounts;

public record ProfileDto(
    Guid Id,
    string Email,
    bool EmailVerified,
    string Name,
    string? Phone,
    string? Address,
    DateOnly? DateOfBirth,
    string? PhotoUrl,
    AccountType? AccountType,
    bool IsPlatformAdmin);

// Phone is only a contact detail. It is never used to log in.
public record UpdateProfileRequest(string Name, string? Phone, string? Address, DateOnly? DateOfBirth);

public record SelectRoleRequest(AccountType AccountType);

public record CreateWorkspaceRequest(string Name, OrganizationType Type, string? Phone, string? Address);

public record WorkspaceDto(Guid OrganizationId, string Name, OrganizationType Type, UserRole Role);

public class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Phone).Must(PhoneHelper.IsValid)
            .When(x => !string.IsNullOrWhiteSpace(x.Phone))
            .WithMessage("Phone number is not valid.");
        RuleFor(x => x.Address).MaximumLength(500);
        RuleFor(x => x.DateOfBirth)
            .Must(d => d is null || (d.Value <= BdTime.Today && d.Value.Year >= 1900))
            .WithMessage("Date of birth is not valid.");
    }
}

public class SelectRoleRequestValidator : AbstractValidator<SelectRoleRequest>
{
    public SelectRoleRequestValidator()
    {
        RuleFor(x => x.AccountType).IsInEnum();
    }
}

public class CreateWorkspaceRequestValidator : AbstractValidator<CreateWorkspaceRequest>
{
    public CreateWorkspaceRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Phone).Must(PhoneHelper.IsValid)
            .When(x => !string.IsNullOrWhiteSpace(x.Phone))
            .WithMessage("Phone number is not valid.");
        RuleFor(x => x.Address).MaximumLength(500);
    }
}