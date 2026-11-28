using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.OnlinePayments;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Infrastructure.Payments;

// Uses Stripe's REST API directly, so there is no SDK version to keep in sync.
public class StripeGateway : IPaymentGateway, IStripeWebhookVerifier
{
    private const string ApiBase = "https://api.stripe.com/v1";

    private readonly HttpClient _http;
    private readonly StripeSettings _settings;
    private readonly PaymentSettings _payments;
    private readonly ILogger<StripeGateway> _logger;

    public StripeGateway(
        HttpClient http,
        IOptions<StripeSettings> settings,
        IOptions<PaymentSettings> payments,
        ILogger<StripeGateway> logger)
    {
        _http = http;
        _settings = settings.Value;
        _payments = payments.Value;
        _logger = logger;
    }

    public PaymentProvider Provider => PaymentProvider.Stripe;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_settings.SecretKey);

    private string Currency => _settings.Currency.Trim().ToLowerInvariant();

    public (string Currency, long AmountMinor) Quote(decimal amountBdt)
    {
        if (Currency == "bdt")
            return (Currency, (long)Math.Round(amountBdt * 100m, MidpointRounding.AwayFromZero));

        var rate = _settings.BdtPerUnit <= 0 ? 1m : _settings.BdtPerUnit;
        return (Currency, (long)Math.Round(amountBdt / rate * 100m, MidpointRounding.AwayFromZero));
    }

    public async Task<GatewayInitResult> InitiateAsync(GatewayInitRequest request, CancellationToken ct)
    {
        var callback = $"{_payments.PublicBaseUrl.TrimEnd('/')}/api/payments/online/stripe";
        var reference = Uri.EscapeDataString(request.Reference);

        var form = new Dictionary<string, string>
        {
            ["mode"] = "payment",
            ["success_url"] = $"{callback}/return?ref={reference}",
            ["cancel_url"] = $"{callback}/cancel?ref={reference}",
            ["client_reference_id"] = request.Reference,
            ["metadata[reference]"] = request.Reference,
            ["line_items[0][quantity]"] = "1",
            ["line_items[0][price_data][currency]"] = request.Currency,
            ["line_items[0][price_data][unit_amount]"] = request.AmountMinor.ToString(),
            ["line_items[0][price_data][product_data][name]"] = request.Description
        };

        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, $"{ApiBase}/checkout/sessions")
            {
                Content = new FormUrlEncodedContent(form)
            };
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.SecretKey);
            message.Headers.Add("Idempotency-Key", request.Reference);

            using var response = await _http.SendAsync(message, ct);
            var json = await response.Content.ReadAsStringAsync(ct);

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (response.IsSuccessStatusCode)
            {
                var url = JsonReader.Str(root, "url");
                var id = JsonReader.Str(root, "id");
                if (!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(id))
                    return new GatewayInitResult(true, url, id, null);
            }

            string? error = null;
            if (root.TryGetProperty("error", out var err)) error = JsonReader.Str(err, "message");

            _logger.LogWarning("Stripe initiate failed for {Reference}: {Error}", request.Reference, error);
            return new GatewayInitResult(false, null, null, error ?? "Unknown error");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _logger.LogError(ex, "Stripe initiate error for {Reference}", request.Reference);
            return new GatewayInitResult(false, null, null, "Gateway is not reachable.");
        }
    }

    public async Task<GatewayVerification> VerifyAsync(GatewayVerifyRequest request, CancellationToken ct)
    {
        var failed = new GatewayVerification(VerifyOutcome.Failed, null, 0, string.Empty);

        if (string.IsNullOrWhiteSpace(request.ProviderSessionId)) return failed;

        try
        {
            using var message = new HttpRequestMessage(
                HttpMethod.Get, $"{ApiBase}/checkout/sessions/{Uri.EscapeDataString(request.ProviderSessionId)}");
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.SecretKey);

            using var response = await _http.SendAsync(message, ct);
            if (!response.IsSuccessStatusCode) return failed;

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!string.Equals(JsonReader.Str(root, "client_reference_id"), request.Reference, StringComparison.Ordinal))
            {
                _logger.LogWarning("Stripe reference mismatch for {Reference}", request.Reference);
                return failed;
            }

            var paymentStatus = JsonReader.Str(root, "payment_status");
            var sessionStatus = JsonReader.Str(root, "status");
            var currency = (JsonReader.Str(root, "currency") ?? string.Empty).ToLowerInvariant();
            long.TryParse(JsonReader.Str(root, "amount_total"), out var amount);
            var paymentIntent = JsonReader.Str(root, "payment_intent");

            if (paymentStatus == "paid")
                return new GatewayVerification(VerifyOutcome.Paid, paymentIntent, amount, currency);

            if (sessionStatus == "expired") return failed;

            return new GatewayVerification(VerifyOutcome.Pending, paymentIntent, amount, currency);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _logger.LogError(ex, "Stripe verify error for {Reference}", request.Reference);
            return new GatewayVerification(VerifyOutcome.Pending, null, 0, string.Empty);
        }
    }

    // Checks the Stripe-Signature header (HMAC-SHA256, 5 minute tolerance), then reads the reference.
    // The webhook only acts as a trigger: the real payment check is VerifyAsync.
    public StripeWebhookResult Parse(string payload, string? signatureHeader)
    {
        var invalid = new StripeWebhookResult(false, null);

        if (string.IsNullOrWhiteSpace(_settings.WebhookSecret) || string.IsNullOrWhiteSpace(signatureHeader))
            return invalid;

        string? timestamp = null;
        var signatures = new List<string>();

        foreach (var part in signatureHeader.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var index = part.IndexOf('=');
            if (index <= 0) continue;

            var key = part[..index];
            var value = part[(index + 1)..];
            if (key == "t") timestamp = value;
            else if (key == "v1") signatures.Add(value);
        }

        if (timestamp is null || signatures.Count == 0 || !long.TryParse(timestamp, out var ts)) return invalid;
        if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts) > 300) return invalid;

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_settings.WebhookSecret));
        var expected = Encoding.ASCII.GetBytes(
            Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{timestamp}.{payload}"))).ToLowerInvariant());

        var valid = signatures.Any(s =>
        {
            var candidate = Encoding.ASCII.GetBytes(s.ToLowerInvariant());
            return candidate.Length == expected.Length && CryptographicOperations.FixedTimeEquals(candidate, expected);
        });

        if (!valid) return invalid;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            var type = JsonReader.Str(root, "type");

            if (type is not ("checkout.session.completed" or "checkout.session.async_payment_succeeded"))
                return new StripeWebhookResult(true, null);

            if (root.TryGetProperty("data", out var data) && data.TryGetProperty("object", out var obj))
                return new StripeWebhookResult(true, JsonReader.Str(obj, "client_reference_id"));
        }
        catch (JsonException)
        {
            // Signature was valid but the body is unusable: ignore it
        }

        return new StripeWebhookResult(true, null);
    }
}