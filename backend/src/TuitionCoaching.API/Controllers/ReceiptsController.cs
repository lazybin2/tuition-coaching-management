using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TuitionCoaching.Application.Payments;

namespace TuitionCoaching.API.Controllers;

[Route("api/receipts")]
public class ReceiptsController : ApiControllerBase
{
    private readonly IPaymentService _payments;

    public ReceiptsController(IPaymentService payments) => _payments = payments;

    // Public: opened when someone scans the QR code on a receipt
    [HttpGet("verify/{receiptNo}")]
    [AllowAnonymous]
    [EnableRateLimiting("public")]
    public async Task<IActionResult> Verify(string receiptNo, CancellationToken ct)
        => ToResult(await _payments.VerifyReceiptAsync(receiptNo, ct));
}