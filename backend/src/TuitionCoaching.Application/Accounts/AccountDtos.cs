using FluentValidation;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Accounts;

public record CreateLoginsRequest(bool CreateStudentLogin, string? StudentPhone, bool CreateGuardianLogin);

// TemporaryPassword is shown only once. It is null when an existing guardian account was reused.
public record CreatedLogin(Guid UserId, string Phone, string? TemporaryPassword, bool AlreadyExisted);

public record CreateLoginsResult(CreatedLogin? Student, CreatedLogin? Guardian);

public record ParentTokenDto(string ParentToken);

public class CreateLoginsRequestValidator : AbstractValidator<CreateLoginsRequest>
{
    public CreateLoginsRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => x.CreateStudentLogin || x.CreateGuardianLogin)
            .WithMessage("Choose at least one login to create.");

        RuleFor(x => x.StudentPhone)
            .Must(PhoneHelper.IsValid)
            .When(x => x.CreateStudentLogin)
            .WithMessage("Student phone number is not valid.");
    }
}