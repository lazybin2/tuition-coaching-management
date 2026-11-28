using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.OnlinePayments;

public enum VerifyOutcome
{
    Paid = 1,
    Pending = 2,
    Failed = 3
}

public record GatewayInitRequest(
    string Reference,
    decimal AmountBdt,
    string Currency,
    long AmountMinor,
    string CustomerName,
    string CustomerPhone,
    string Description);

public record GatewayInitResult(bool Success, string? CheckoutUrl, string? SessionId, string? Error);

public record GatewayVerifyRequest(string Reference, string? ProviderSessionId, string? ValidationId);

public record GatewayVerification(VerifyOutcome Outcome, string? ProviderTransactionId, long AmountMinor, string Currency);

// Every payment provider implements this, so adding a new one never touches the business logic
public interface IPaymentGateway
{
    PaymentProvider Provider { get; }
    bool IsConfigured { get; }

    // Converts a BDT amount to the currency and minor units the gateway will charge
    (string Currency, long AmountMinor) Quote(decimal amountBdt);

    Task<GatewayInitResult> InitiateAsync(GatewayInitRequest request, CancellationToken ct);

    // Asks the gateway server directly whether the money was received
    Task<GatewayVerification> VerifyAsync(GatewayVerifyRequest request, CancellationToken ct);
}

public record StripeWebhookResult(bool SignatureValid, string? Reference);

public interface IStripeWebhookVerifier
{
    StripeWebhookResult Parse(string payload, string? signatureHeader);
}