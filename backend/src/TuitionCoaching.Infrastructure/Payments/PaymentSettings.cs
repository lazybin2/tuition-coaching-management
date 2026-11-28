namespace TuitionCoaching.Infrastructure.Payments;

public class PaymentSettings
{
    public const string SectionName = "Payments";

    // Public address of this API. Gateways redirect the browser back here.
    public string PublicBaseUrl { get; set; } = "http://localhost:5216";

    // Where the user lands after paying (the Next.js app)
    public string FrontendBaseUrl { get; set; } = "http://localhost:3000";

    // SSLCommerz requires an email even when we do not have one
    public string DefaultCustomerEmail { get; set; } = "noreply@example.com";
}

public class SslCommerzSettings
{
    public const string SectionName = "SslCommerz";

    public string StoreId { get; set; } = string.Empty;
    public string StorePassword { get; set; } = string.Empty;
    public bool IsSandbox { get; set; } = true;
}

public class StripeSettings
{
    public const string SectionName = "Stripe";

    public string SecretKey { get; set; } = string.Empty;
    public string WebhookSecret { get; set; } = string.Empty;

    // Currency charged by Stripe, for example "usd"
    public string Currency { get; set; } = "usd";

    // How many BDT equal 1 unit of the Stripe currency
    public decimal BdtPerUnit { get; set; } = 120m;
}