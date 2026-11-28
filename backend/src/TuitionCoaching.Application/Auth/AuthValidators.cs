using FluentValidation;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Auth;

public class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Phone).Must(PhoneHelper.IsValid).WithMessage("Phone number is not valid.");
        RuleFor(x => x.Password).NotEmpty().MinimumLength(8).MaximumLength(100);
        RuleFor(x => x.OrganizationName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.OrganizationType).IsInEnum();
    }
}

public class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Phone).Must(PhoneHelper.IsValid).WithMessage("Phone number is not valid.");
        RuleFor(x => x.Password).NotEmpty().MaximumLength(100);
    }
}

public class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(100);
        RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(8).MaximumLength(100);
    }
}

public class ExternalLoginRequestValidator : AbstractValidator<ExternalLoginRequest>
{
    public ExternalLoginRequestValidator()
    {
        RuleFor(x => x.IdToken).NotEmpty().MaximumLength(8192);
        RuleFor(x => x.Name).MaximumLength(200);
        RuleFor(x => x.OrganizationName).MaximumLength(200);
        RuleFor(x => x.OrganizationType).IsInEnum().When(x => x.OrganizationType.HasValue);
    }
}

public class LinkExternalRequestValidator : AbstractValidator<LinkExternalRequest>
{
    public LinkExternalRequestValidator()
    {
        RuleFor(x => x.IdToken).NotEmpty().MaximumLength(8192);
    }
}