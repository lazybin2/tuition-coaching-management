using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Payments;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Infrastructure.Persistence;
using TuitionCoaching.Application.Notifications;

namespace TuitionCoaching.Infrastructure.Services;

public class PaymentService : IPaymentService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly INotificationService _notifications;

    public PaymentService(AppDbContext db, ICurrentUserService currentUser, INotificationService notifications)
    {
        _db = db;
        _currentUser = currentUser;
        _notifications = notifications;
    }

    // Manual payments: Cash, bKash, Nagad (recorded by Owner or Accountant)
    public async Task<Result<PaymentDto>> RecordAsync(RecordPaymentRequest request, CancellationToken ct)
    {
        var paidOn = request.PaidOn ?? BdTime.Today;
        if (paidOn > BdTime.Today)
            return Failures.Validation<PaymentDto>("Payment date cannot be in the future.");

        var transactionId = string.IsNullOrWhiteSpace(request.TransactionId) ? null : request.TransactionId.Trim();

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Serializes payments on the same fee, so two people cannot overpay it together.
        // The lock is released automatically at commit or rollback.
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({request.FeeId.ToString()}))", ct);

        var fee = await _db.Fees
            .Where(f => f.Id == request.FeeId)
            .Select(f => new { f.Id, Net = f.Amount - f.Discount, Paid = f.Payments.Sum(p => p.Amount) })
            .FirstOrDefaultAsync(ct);

        if (fee is null) return Failures.NotFound<PaymentDto>("Fee");

        var balance = fee.Net - fee.Paid;
        if (balance <= 0) return Failures.Validation<PaymentDto>("This fee is already fully paid.");

        if (request.Amount > balance)
            return Failures.Validation<PaymentDto>($"Amount is more than the remaining balance ({balance:0.##}).");

        // The same bKash/Nagad transaction id must not be used twice
        if (transactionId is not null &&
            await _db.Payments.AnyAsync(p => p.Method == request.Method && p.TransactionId == transactionId, ct))
        {
            return Failures.Conflict<PaymentDto>("This transaction ID has already been recorded.");
        }

        var payment = new Payment
        {
            FeeId = fee.Id,
            Amount = request.Amount,
            Method = request.Method,
            TransactionId = transactionId,
            PaidOn = paidOn,
            ReceivedBy = _currentUser.UserId,
            ReceiptNo = ReceiptNumber.Generate()
        };

        _db.Payments.Add(payment);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        // Email the guardian a receipt
        await _notifications.QueuePaymentReceiptAsync(payment.Id, ct);

        return Result<PaymentDto>.Success(new PaymentDto(
            payment.Id, payment.FeeId, payment.Amount, payment.Method, payment.TransactionId,
            payment.PaidOn, payment.ReceiptNo, balance - request.Amount));
    }

    // Public endpoint used by the QR code on the receipt. Returns only the minimum data.
    public async Task<Result<ReceiptVerification>> VerifyReceiptAsync(string receiptNo, CancellationToken ct)
    {
        var number = (receiptNo ?? string.Empty).Trim().ToUpperInvariant();
        if (number.Length is 0 or > 50) return Failures.NotFound<ReceiptVerification>("Receipt");

        // No logged-in user here, so the tenant filter is bypassed on purpose
        var row = await _db.Payments.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.ReceiptNo == number)
            .Select(p => new
            {
                p.ReceiptNo,
                p.Amount,
                p.Method,
                p.PaidOn,
                p.OrganizationId,
                FeeMonth = p.Fee.Month,
                StudentName = p.Fee.Enrollment.Student.Name,
                BatchName = p.Fee.Enrollment.Batch.Name
            })
            .FirstOrDefaultAsync(ct);

        if (row is null) return Failures.NotFound<ReceiptVerification>("Receipt");

        var institution = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == row.OrganizationId)
            .Select(o => o.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        return Result<ReceiptVerification>.Success(new ReceiptVerification(
            row.ReceiptNo, institution, Mask(row.StudentName), row.BatchName,
            row.FeeMonth, row.Amount, row.Method, row.PaidOn));
    }

    // "Karim Uddin" becomes "K*** U***"
    private static string Mask(string name)
        => string.Join(" ", name
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w[0] + new string('*', Math.Min(w.Length - 1, 3))));
}