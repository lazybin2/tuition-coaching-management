using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.OnlinePayments;

public interface IOnlinePaymentService
{
    Task<Result<InitiatePaymentResponse>> InitiateAsync(InitiatePaymentRequest request, CancellationToken ct);

    // Called by gateway callbacks, IPN and webhooks (anonymous). Safe to call many times.
    Task<Result<OnlinePaymentOutcome>> CompleteAsync(
        PaymentProvider provider, string reference, string? validationId, CancellationToken ct);

    Task<Result<OnlinePaymentStatusDto>> GetStatusAsync(string reference, CancellationToken ct);
}