using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Payments;

public interface IPaymentService
{
    Task<Result<PaymentDto>> RecordAsync(RecordPaymentRequest request, CancellationToken ct);
    Task<Result<ReceiptVerification>> VerifyReceiptAsync(string receiptNo, CancellationToken ct);
}