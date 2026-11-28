using FluentValidation;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Payments;

public record RecordPaymentRequest(
    Guid FeeId,
    decimal Amount,
    PaymentMethod Method,
    string? TransactionId,
    DateOnly? PaidOn);

public record PaymentDto(
    Guid Id,
    Guid FeeId,
    decimal Amount,
    PaymentMethod Method,
    string? TransactionId,
    DateOnly PaidOn,
    string ReceiptNo,
    decimal BalanceAfter);

// Public data only: the student name is masked
public record ReceiptVerification(
    string ReceiptNo,
    string Institution,
    string StudentName,
    string BatchName,
    DateOnly FeeMonth,
    decimal Amount,
    PaymentMethod Method,
    DateOnly PaidOn);

public class RecordPaymentRequestValidator : AbstractValidator<RecordPaymentRequest>
{
    public RecordPaymentRequestValidator()
    {
        RuleFor(x => x.FeeId).NotEmpty();

        RuleFor(x => x.Amount)
            .GreaterThan(0)
            .LessThanOrEqualTo(1_000_000)
            .Must(a => decimal.Round(a, 2) == a)
            .WithMessage("Amount can have at most 2 decimal places.");

        RuleFor(x => x.Method)
            .Must(m => m is PaymentMethod.Cash or PaymentMethod.Bkash or PaymentMethod.Nagad)
            .WithMessage("Method must be Cash, Bkash or Nagad. Online payments go through the payment gateway.");

        RuleFor(x => x.TransactionId).MaximumLength(100);

        RuleFor(x => x.TransactionId)
            .NotEmpty()
            .When(x => x.Method is PaymentMethod.Bkash or PaymentMethod.Nagad)
            .WithMessage("Transaction ID is required for bKash and Nagad.");
    }
}