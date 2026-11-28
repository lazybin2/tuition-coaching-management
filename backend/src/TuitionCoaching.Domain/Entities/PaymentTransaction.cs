using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// One attempt to pay a fee through an online gateway.
// A Payment row is created only after the gateway confirms the money.
public class PaymentTransaction : TenantEntity
{
    public Guid FeeId { get; set; }
    public Fee Fee { get; set; } = null!;

    public PaymentProvider Provider { get; set; }

    // Our own unique id sent to the gateway (SSLCommerz tran_id, Stripe client_reference_id)
    public string Reference { get; set; } = string.Empty;

    // Amount in BDT that will be credited to the fee
    public decimal Amount { get; set; }

    // What the gateway actually charges, in minor units (cents / poisha)
    public string ChargeCurrency { get; set; } = "BDT";
    public long ChargeAmountMinor { get; set; }

    public OnlinePaymentStatus Status { get; set; } = OnlinePaymentStatus.Pending;

    public string? ProviderSessionId { get; set; }
    public string? ProviderTransactionId { get; set; }

    public Guid? PaymentId { get; set; }
    public Guid? InitiatedBy { get; set; }
    public DateTime? CompletedAt { get; set; }
}