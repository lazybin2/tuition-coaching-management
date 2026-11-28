using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.OnlinePayments;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Infrastructure.Payments;

public class SslCommerzGateway : IPaymentGateway
{
    private readonly HttpClient _http;
    private readonly SslCommerzSettings _settings;
    private readonly PaymentSettings _payments;
    private readonly ILogger<SslCommerzGateway> _logger;

    public SslCommerzGateway(
        HttpClient http,
        IOptions<SslCommerzSettings> settings,
        IOptions<PaymentSettings> payments,
        ILogger<SslCommerzGateway> logger)
    {
        _http = http;
        _settings = settings.Value;
        _payments = payments.Value;
        _logger = logger;
    }

    public PaymentProvider Provider => PaymentProvider.SslCommerz;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_settings.StoreId) && !string.IsNullOrWhiteSpace(_settings.StorePassword);

    private string Host => _settings.IsSandbox ? "https://sandbox.sslcommerz.com" : "https://securepay.sslcommerz.com";

    // SSLCommerz charges in BDT: 1 taka = 100 poisha
    public (string Currency, long AmountMinor) Quote(decimal amountBdt)
        => ("BDT", (long)Math.Round(amountBdt * 100m, MidpointRounding.AwayFromZero));

    public async Task<GatewayInitResult> InitiateAsync(GatewayInitRequest request, CancellationToken ct)
    {
        var callback = $"{_payments.PublicBaseUrl.TrimEnd('/')}/api/payments/online/sslcommerz";

        var form = new Dictionary<string, string>
        {
            ["store_id"] = _settings.StoreId,
            ["store_passwd"] = _settings.StorePassword,
            ["total_amount"] = request.AmountBdt.ToString("0.00", CultureInfo.InvariantCulture),
            ["currency"] = "BDT",
            ["tran_id"] = request.Reference,
            ["success_url"] = $"{callback}/success",
            ["fail_url"] = $"{callback}/fail",
            ["cancel_url"] = $"{callback}/cancel",
            ["ipn_url"] = $"{callback}/ipn",
            ["cus_name"] = request.CustomerName,
            ["cus_email"] = _payments.DefaultCustomerEmail,
            ["cus_add1"] = "Dhaka",
            ["cus_city"] = "Dhaka",
            ["cus_country"] = "Bangladesh",
            ["cus_phone"] = request.CustomerPhone,
            ["shipping_method"] = "NO",
            ["product_name"] = request.Description,
            ["product_category"] = "Education",
            ["product_profile"] = "non-physical-goods"
        };

        try
        {
            using var response = await _http.PostAsync(
                $"{Host}/gwprocess/v4/api.php", new FormUrlEncodedContent(form), ct);
            var json = await response.Content.ReadAsStringAsync(ct);

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (JsonReader.Str(root, "status") == "SUCCESS")
            {
                var url = JsonReader.Str(root, "GatewayPageURL");
                if (!string.IsNullOrWhiteSpace(url))
                    return new GatewayInitResult(true, url, JsonReader.Str(root, "sessionkey"), null);
            }

            var reason = JsonReader.Str(root, "failedreason") ?? "Unknown error";
            _logger.LogWarning("SSLCommerz initiate failed for {Reference}: {Reason}", request.Reference, reason);
            return new GatewayInitResult(false, null, null, reason);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _logger.LogError(ex, "SSLCommerz initiate error for {Reference}", request.Reference);
            return new GatewayInitResult(false, null, null, "Gateway is not reachable.");
        }
    }

    public async Task<GatewayVerification> VerifyAsync(GatewayVerifyRequest request, CancellationToken ct)
    {
        var failed = new GatewayVerification(VerifyOutcome.Failed, null, 0, string.Empty);

        if (string.IsNullOrWhiteSpace(request.ValidationId)) return failed;

        var url = $"{Host}/validator/api/validationserverAPI.php" +
                  $"?val_id={Uri.EscapeDataString(request.ValidationId)}" +
                  $"&store_id={Uri.EscapeDataString(_settings.StoreId)}" +
                  $"&store_passwd={Uri.EscapeDataString(_settings.StorePassword)}&format=json";

        try
        {
            var json = await _http.GetStringAsync(url, ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var status = JsonReader.Str(root, "status");
            if (status is not ("VALID" or "VALIDATED")) return failed;

            // The validated transaction must be the one we are asking about
            if (!string.Equals(JsonReader.Str(root, "tran_id"), request.Reference, StringComparison.Ordinal))
            {
                _logger.LogWarning("SSLCommerz tran_id mismatch for {Reference}", request.Reference);
                return failed;
            }

            var currency = JsonReader.Str(root, "currency_type") ?? JsonReader.Str(root, "currency") ?? string.Empty;
            var amountText = JsonReader.Str(root, "currency_amount") ?? JsonReader.Str(root, "amount");
            if (!JsonReader.TryToMinor(amountText, out var minor)) return failed;

            var bankTranId = JsonReader.Str(root, "bank_tran_id");

            // risk_level 1 means SSLCommerz flagged the payment as risky: keep it pending for manual review
            if (JsonReader.Str(root, "risk_level") == "1")
            {
                _logger.LogWarning("SSLCommerz risky payment held for {Reference}", request.Reference);
                return new GatewayVerification(VerifyOutcome.Pending, bankTranId, minor, currency);
            }

            return new GatewayVerification(VerifyOutcome.Paid, bankTranId, minor, currency);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _logger.LogError(ex, "SSLCommerz verify error for {Reference}", request.Reference);
            return new GatewayVerification(VerifyOutcome.Pending, null, 0, string.Empty);
        }
    }
}