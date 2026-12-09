using FluentValidation;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Students;

public record StudentRequest(
    string Name,
    string ClassName,
    string? School,
    string GuardianName,
    string? GuardianPhone,
    DateOnly? AdmissionDate,
    string? GuardianEmail = null);

public record StudentListItem(
    Guid Id,
    string Name,
    string ClassName,
    string? School,
    string GuardianName,
    string GuardianPhone,
    DateOnly AdmissionDate,
    bool IsActive);

public record StudentEnrollmentInfo(
    Guid EnrollmentId,
    Guid BatchId,
    string BatchName,
    string Subject,
    decimal Discount,
    bool IsActive);

// ParentToken is null for teachers: only Owner and Staff can see the private report link token
public record StudentDetail(
    Guid Id,
    string Name,
    string ClassName,
    string? School,
    string GuardianName,
    string GuardianPhone,
    DateOnly AdmissionDate,
    bool IsActive,
    string? ParentToken,
    IReadOnlyList<StudentEnrollmentInfo> Enrollments,
    string? GuardianEmail = null,
    string? PhotoUrl = null);

public class StudentListQuery
{
    public string? Q { get; set; }
    public string? ClassName { get; set; }
    public bool? IsActive { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public class StudentRequestValidator : AbstractValidator<StudentRequest>
{
    public StudentRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ClassName).NotEmpty().MaximumLength(50);
        RuleFor(x => x.School).MaximumLength(200);
        RuleFor(x => x.GuardianName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.GuardianPhone).Must(PhoneHelper.IsValid).WithMessage("Guardian phone number is not valid.");
        RuleFor(x => x.GuardianEmail)
            .EmailAddress().MaximumLength(254)
            .When(x => !string.IsNullOrWhiteSpace(x.GuardianEmail))
            .WithMessage("Guardian email is not valid.");
        RuleFor(x => x.GuardianPhone)
            .Must(p => string.IsNullOrWhiteSpace(p) || PhoneHelper.IsValid(p))
            .WithMessage("Guardian phone number is not valid.");
    }
}
public record ParentTokenDto(string ParentToken);