using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Fees;

// Month example: "2026-11-01" (any day of the month is accepted)
public record GenerateFeesRequest(DateOnly Month, Guid? BatchId, int DueDay = 10);

public record GenerateFeesResult(DateOnly Month, int Created, int AlreadyExisted);

public enum FeeStatus
{
    Unpaid = 1,
    Partial = 2,
    Paid = 3
}

public record FeeDto(
    Guid Id,
    Guid EnrollmentId,
    Guid StudentId,
    string StudentName,
    Guid BatchId,
    string BatchName,
    DateOnly Month,
    decimal Amount,
    decimal Discount,
    decimal NetAmount,
    decimal Paid,
    decimal Balance,
    DateOnly DueDate,
    FeeStatus Status,
    bool IsOverdue);

public record PaymentSummary(
    Guid Id,
    decimal Amount,
    PaymentMethod Method,
    string? TransactionId,
    DateOnly PaidOn,
    string ReceiptNo);

public record FeeDetail(FeeDto Fee, IReadOnlyList<PaymentSummary> Payments);

public class FeeListQuery
{
    public DateOnly? Month { get; set; }
    public Guid? StudentId { get; set; }
    public Guid? BatchId { get; set; }
    public FeeStatus? Status { get; set; }
    public bool OnlyOverdue { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public class GenerateFeesRequestValidator : AbstractValidator<GenerateFeesRequest>
{
    public GenerateFeesRequestValidator()
    {
        RuleFor(x => x.Month).Must(m => m != default).WithMessage("Month is required.");
        RuleFor(x => x.DueDay).InclusiveBetween(1, 28);
    }
}