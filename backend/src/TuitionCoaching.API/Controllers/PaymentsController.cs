using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Payments;
using TuitionCoaching.Application.Receipts;

namespace TuitionCoaching.API.Controllers;

[Route("api/payments")]
[Authorize(Policy = Policies.FeeManage)]
public class PaymentsController : ApiControllerBase
{
    private readonly IPaymentService _payments;
    private readonly IReceiptService _receipts;

    public PaymentsController(IPaymentService payments, IReceiptService receipts)
    {
        _payments = payments;
        _receipts = receipts;
    }

    // Cash, bKash or Nagad received in person
    [HttpPost]
    public async Task<IActionResult> Record(RecordPaymentRequest request, CancellationToken ct)
        => ToResult(await _payments.RecordAsync(request, ct));

    // Downloads the PDF receipt of one payment
    [HttpGet("{id:guid}/receipt")]
    public async Task<IActionResult> Receipt(Guid id, CancellationToken ct)
    {
        var result = await _receipts.GetPdfAsync(id, ct);
        if (!result.Succeeded) return ToResult(result);

        return File(result.Value!.Content, "application/pdf", result.Value.FileName);
    }
}