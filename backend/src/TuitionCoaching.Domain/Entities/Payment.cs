using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

public class Payment : TenantEntity
{
    public Guid FeeId { get; set; }
    public Fee Fee { get; set; } = null!;

    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public string? TransactionId { get; set; }
    public DateOnly PaidOn { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);

    // User who received the money
    public Guid? ReceivedBy { get; set; }

    // Unique number printed on the receipt and in the QR code
    public string ReceiptNo { get; set; } = string.Empty;
}