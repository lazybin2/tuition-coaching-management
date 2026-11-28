using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Receipts;
using TuitionCoaching.Infrastructure.Payments;
using TuitionCoaching.Infrastructure.Persistence;
using TuitionCoaching.Infrastructure.Reports;

namespace TuitionCoaching.Infrastructure.Services;

public class ReceiptService : IReceiptService
{
    private readonly AppDbContext _db;
    private readonly PaymentSettings _settings;

    public ReceiptService(AppDbContext db, IOptions<PaymentSettings> settings)
    {
        _db = db;
        _settings = settings.Value;
    }

    public async Task<Result<ReceiptFile>> GetPdfAsync(Guid paymentId, CancellationToken ct)
    {
        // Tenant filter is automatic: another institution's payment returns "not found"
        var row = await _db.Payments.AsNoTracking()
            .Where(p => p.Id == paymentId)
            .Select(p => new
            {
                p.ReceiptNo,
                p.Amount,
                p.Method,
                p.PaidOn,
                p.TransactionId,
                p.ReceivedBy,
                p.CreatedAt,
                p.OrganizationId,
                p.FeeId,
                FeeMonth = p.Fee.Month,
                FeeNet = p.Fee.Amount - p.Fee.Discount,
                StudentName = p.Fee.Enrollment.Student.Name,
                ClassName = p.Fee.Enrollment.Student.ClassName,
                BatchName = p.Fee.Enrollment.Batch.Name
            })
            .FirstOrDefaultAsync(ct);

        if (row is null) return Failures.NotFound<ReceiptFile>("Payment");

        // Balance right after THIS payment = net fee minus all payments made up to this one
        var paidUpToNow = await _db.Payments
            .Where(x => x.FeeId == row.FeeId && x.CreatedAt <= row.CreatedAt)
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;

        var balanceAfter = Math.Max(0m, row.FeeNet - paidUpToNow);

        var org = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == row.OrganizationId)
            .Select(o => new { o.Name, o.Phone, o.Address })
            .FirstOrDefaultAsync(ct);

        string? receivedBy = null;
        if (row.ReceivedBy is { } userId)
        {
            receivedBy = await _db.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.Name)
                .FirstOrDefaultAsync(ct);
        }

        var verifyUrl = $"{_settings.FrontendBaseUrl.TrimEnd('/')}/verify/{row.ReceiptNo}";

        var data = new ReceiptPdfData(
            org?.Name ?? string.Empty, org?.Phone, org?.Address,
            row.ReceiptNo, row.PaidOn, row.StudentName, row.ClassName, row.BatchName,
            row.FeeMonth, row.Amount, row.Method, row.TransactionId,
            balanceAfter, receivedBy, verifyUrl);

        // PDF drawing is CPU work: keep it off the request thread
        var bytes = await Task.Run(() => ReceiptPdfBuilder.Build(data), ct);

        return Result<ReceiptFile>.Success(new ReceiptFile(bytes, $"{row.ReceiptNo}.pdf"));
    }
}