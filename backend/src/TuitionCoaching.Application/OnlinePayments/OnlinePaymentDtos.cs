using FluentValidation;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.OnlinePayments;

// Amount = null means "pay the full remaining balance"
public record InitiatePaymentRequest(Guid FeeId, PaymentProvider Provider, decimal? Amount);

public record InitiatePaymentResponse(
    string Reference,
    string CheckoutUrl,
    PaymentProvider Provider,
    decimal Amount,
    string ChargeCurrency,
    decimal ChargeAmount);

public record OnlinePaymentStatusDto(
    string Reference,
    OnlinePaymentStatus Status,
    decimal Amount,
    Guid FeeId,
    string? ReceiptNo);

public record OnlinePaymentOutcome(string Reference, OnlinePaymentStatus Status);

public class InitiatePaymentRequestValidator : AbstractValidator<InitiatePaymentRequest>
{
    public InitiatePaymentRequestValidator()
    {
        RuleFor(x => x.FeeId).NotEmpty();
        RuleFor(x => x.Provider).IsInEnum();
        RuleFor(x => x.Amount)
            .Must(a => a!.Value > 0 && decimal.Round(a.Value, 2) == a.Value)
            .When(x => x.Amount.HasValue)
            .WithMessage("Amount must be positive with at most 2 decimal places.");
    }
}