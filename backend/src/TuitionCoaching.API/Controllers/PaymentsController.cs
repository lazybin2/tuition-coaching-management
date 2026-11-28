using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Payments;

namespace TuitionCoaching.API.Controllers;

[Route("api/payments")]
[Authorize(Policy = Policies.FeeManage)]
public class PaymentsController : ApiControllerBase
{
    private readonly IPaymentService _payments;

    public PaymentsController(IPaymentService payments) => _payments = payments;

    // Cash, bKash or Nagad received in person
    [HttpPost]
    public async Task<IActionResult> Record(RecordPaymentRequest request, CancellationToken ct)
        => ToResult(await _payments.RecordAsync(request, ct));
}