using FluentValidation;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Enrollments;

public record EnrollRequest(Guid StudentId, Guid BatchId, decimal Discount, DateOnly? JoinedDate);

public record UpdateEnrollmentRequest(decimal Discount);

public record EnrollmentDto(
    Guid Id,
    Guid StudentId,
    string StudentName,
    string StudentClass,
    Guid BatchId,
    string BatchName,
    DateOnly JoinedDate,
    decimal Discount,
    decimal MonthlyFee,
    decimal NetMonthlyFee,
    bool IsActive);

public class EnrollmentListQuery
{
    // Default: only active students in the batch roster
    public bool? IsActive { get; set; } = true;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public class EnrollRequestValidator : AbstractValidator<EnrollRequest>
{
    public EnrollRequestValidator()
    {
        RuleFor(x => x.StudentId).NotEmpty();
        RuleFor(x => x.BatchId).NotEmpty();
        RuleFor(x => x.Discount).GreaterThanOrEqualTo(0);
    }
}

public class UpdateEnrollmentRequestValidator : AbstractValidator<UpdateEnrollmentRequest>
{
    public UpdateEnrollmentRequestValidator()
    {
        RuleFor(x => x.Discount).GreaterThanOrEqualTo(0);
    }
}