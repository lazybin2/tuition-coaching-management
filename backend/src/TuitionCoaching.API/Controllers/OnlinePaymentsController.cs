using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.OnlinePayments;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Payments;

namespace TuitionCoaching.API.Controllers;

[Route("api/payments/online")]
public class OnlinePaymentsController : ApiControllerBase
{
    private readonly IOnlinePaymentService _online;
    private readonly IStripeWebhookVerifier _stripe;
    private readonly PaymentSettings _settings;

    public OnlinePaymentsController(
        IOnlinePaymentService online, IStripeWebhookVerifier stripe, IOptions<PaymentSettings> settings)
    {
        _online = online;
        _stripe = stripe;
        _settings = settings.Value;
    }

    // ---------- For logged-in users ----------

    // Returns a checkoutUrl. Open it in the browser (or send it to the guardian on WhatsApp).
    [HttpPost("initiate")]
    [Authorize(Policy = Policies.OnlinePay)]
    public async Task<IActionResult> Initiate(InitiatePaymentRequest request, CancellationToken ct)
        => ToResult(await _online.InitiateAsync(request, ct));

    [HttpGet("{reference}")]
    [Authorize(Policy = Policies.OnlinePay)]
    public async Task<IActionResult> Status(string reference, CancellationToken ct)
        => ToResult(await _online.GetStatusAsync(reference, ct));

    // ---------- SSLCommerz (anonymous: called by the gateway or the browser) ----------

    [HttpPost("sslcommerz/success")]
    [AllowAnonymous]
    public async Task<IActionResult> SslSuccess(
        [FromForm(Name = "tran_id")] string? tranId,
        [FromForm(Name = "val_id")] string? valId,
        CancellationToken ct)
    {
        var result = await _online.CompleteAsync(PaymentProvider.SslCommerz, tranId ?? string.Empty, valId, ct);
        return RedirectToFrontend(ToStatus(result), tranId);
    }

    [HttpPost("sslcommerz/fail")]
    [AllowAnonymous]
    public IActionResult SslFail([FromForm(Name = "tran_id")] string? tranId)
        => RedirectToFrontend("failed", tranId);

    [HttpPost("sslcommerz/cancel")]
    [AllowAnonymous]
    public IActionResult SslCancel([FromForm(Name = "tran_id")] string? tranId)
        => RedirectToFrontend("cancelled", tranId);

    // Server-to-server notification. Needs a public URL, so it is not reachable on localhost.
    [HttpPost("sslcommerz/ipn")]
    [AllowAnonymous]
    public async Task<IActionResult> SslIpn(
        [FromForm(Name = "tran_id")] string? tranId,
        [FromForm(Name = "val_id")] string? valId,
        CancellationToken ct)
    {
        await _online.CompleteAsync(PaymentProvider.SslCommerz, tranId ?? string.Empty, valId, ct);
        return Ok();
    }

    // ---------- Stripe ----------

    // Stripe sends the browser here after payment. The payment is verified with Stripe's server.
    [HttpGet("stripe/return")]
    [AllowAnonymous]
    public async Task<IActionResult> StripeReturn([FromQuery(Name = "ref")] string? reference, CancellationToken ct)
    {
        var result = await _online.CompleteAsync(PaymentProvider.Stripe, reference ?? string.Empty, null, ct);
        return RedirectToFrontend(ToStatus(result), reference);
    }

    [HttpGet("stripe/cancel")]
    [AllowAnonymous]
    public IActionResult StripeCancel([FromQuery(Name = "ref")] string? reference)
        => RedirectToFrontend("cancelled", reference);

    [HttpPost("stripe/webhook")]
    [AllowAnonymous]
    [RequestSizeLimit(1_000_000)]
    public async Task<IActionResult> StripeWebhook(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var payload = await reader.ReadToEndAsync(ct);

        var parsed = _stripe.Parse(payload, Request.Headers["Stripe-Signature"].FirstOrDefault());
        if (!parsed.SignatureValid) return BadRequest();

        if (parsed.Reference is not null)
            await _online.CompleteAsync(PaymentProvider.Stripe, parsed.Reference, null, ct);

        return Ok();
    }

    // ---------- Helpers ----------

    private static string ToStatus(Result<OnlinePaymentOutcome> result)
        => !result.Succeeded ? "failed"
            : result.Value!.Status == OnlinePaymentStatus.Succeeded ? "success"
            : "pending";

    private IActionResult RedirectToFrontend(string status, string? reference)
    {
        var url = $"{_settings.FrontendBaseUrl.TrimEnd('/')}/payment/result" +
                  $"?status={status}&ref={Uri.EscapeDataString(reference ?? string.Empty)}";
        return Redirect(url);
    }
}