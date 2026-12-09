using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.OnlinePayments;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;
using TuitionCoaching.Application.Notifications;

namespace TuitionCoaching.Infrastructure.Services;

public class OnlinePaymentService : IOnlinePaymentService
{
    private const decimal MinOnlineAmount = 10m;
    private const int MaxPendingAttempts = 5;

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IReadOnlyDictionary<PaymentProvider, IPaymentGateway> _gateways;
    private readonly INotificationService _notifications;
    private readonly ILogger<OnlinePaymentService> _logger;

    public OnlinePaymentService(
        AppDbContext db,
        ICurrentUserService currentUser,
        IEnumerable<IPaymentGateway> gateways,
        INotificationService notifications,
        ILogger<OnlinePaymentService> logger)
    {
        _db = db;
        _currentUser = currentUser;
        _gateways = gateways.ToDictionary(g => g.Provider);
        _notifications = notifications;
        _logger = logger;
    }

    // ---------- Start a payment ----------

    public async Task<Result<InitiatePaymentResponse>> InitiateAsync(InitiatePaymentRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<InitiatePaymentResponse>();

        if (!_gateways.TryGetValue(request.Provider, out var gateway) || !gateway.IsConfigured)
            return Failures.Validation<InitiatePaymentResponse>("This payment method is not available right now.");

        // Students and guardians have no workspace in their token, so their lookup bypasses the
        // tenant filter. Ownership is checked right below (own record, or a linked child).
        var personal = _currentUser.Role is nameof(UserRole.Student) or nameof(UserRole.Guardian);
        var feeSource = personal ? _db.Fees.IgnoreQueryFilters() : _db.Fees;

        var fee = await feeSource.AsNoTracking()
            .Where(f => f.Id == request.FeeId)
            .Select(f => new
            {
                f.Id,
                f.OrganizationId,
                Net = f.Amount - f.Discount,
                Paid = f.Payments.Sum(p => p.Amount),
                f.Month,
                StudentId = f.Enrollment.StudentId,
                StudentName = f.Enrollment.Student.Name,
                StudentUserId = f.Enrollment.Student.UserId,
                f.Enrollment.Student.GuardianName,
                f.Enrollment.Student.GuardianPhone,
                BatchName = f.Enrollment.Batch.Name
            })
            .FirstOrDefaultAsync(ct);

        if (fee is null) return Failures.NotFound<InitiatePaymentResponse>("Fee");

        // Owner and Accountant may pay for anyone. A student pays only for self,
        // a guardian only for linked children. Others get "not found", never "forbidden".
        var role = _currentUser.Role;
        var allowed = role == nameof(UserRole.Owner) || role == nameof(UserRole.Accountant)
            || (role == nameof(UserRole.Student) && fee.StudentUserId == userId)
            || (role == nameof(UserRole.Guardian) &&
                await _db.StudentGuardians.IgnoreQueryFilters().AnyAsync(g => g.StudentId == fee.StudentId && g.GuardianUserId == userId, ct));

        if (!allowed) return Failures.NotFound<InitiatePaymentResponse>("Fee");

        var balance = fee.Net - fee.Paid;
        if (balance <= 0) return Failures.Validation<InitiatePaymentResponse>("This fee is already fully paid.");

        var amount = request.Amount ?? balance;
        if (amount > balance)
            return Failures.Validation<InitiatePaymentResponse>($"Amount is more than the remaining balance ({balance:0.##}).");

        if (amount < MinOnlineAmount && amount != balance)
            return Failures.Validation<InitiatePaymentResponse>($"Minimum online payment is {MinOnlineAmount:0} BDT.");

        // Stops someone from flooding the gateway with unfinished attempts
        var since = DateTime.UtcNow.AddMinutes(-30);
        var pending = await _db.PaymentTransactions.IgnoreQueryFilters().CountAsync(
            t => t.FeeId == fee.Id && t.Status == OnlinePaymentStatus.Pending && t.CreatedAt > since, ct);
        if (pending >= MaxPendingAttempts)
            return Failures.Conflict<InitiatePaymentResponse>("Too many unfinished payment attempts. Please wait a few minutes.");

        var (currency, minor) = gateway.Quote(amount);
        if (minor <= 0) return Failures.Validation<InitiatePaymentResponse>("Amount is too small for this payment method.");

        // 26 characters, unguessable. SSLCommerz allows at most 30.
        var reference = "TC" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));

        var txn = new PaymentTransaction
        {
            FeeId = fee.Id,
            OrganizationId = fee.OrganizationId,
            Provider = request.Provider,
            Reference = reference,
            Amount = amount,
            ChargeCurrency = currency,
            ChargeAmountMinor = minor,
            InitiatedBy = userId
        };

        // Saved BEFORE calling the gateway, so a callback can always find it
        _db.PaymentTransactions.Add(txn);
        await _db.SaveChangesAsync(ct);

        var init = await gateway.InitiateAsync(new GatewayInitRequest(
            reference, amount, currency, minor,
            string.IsNullOrWhiteSpace(fee.GuardianName) ? fee.StudentName : fee.GuardianName,
            string.IsNullOrWhiteSpace(fee.GuardianPhone) ? "01700000000" : fee.GuardianPhone,
            $"{fee.BatchName} fee {fee.Month:yyyy-MM}"), ct);

        if (!init.Success || string.IsNullOrWhiteSpace(init.CheckoutUrl))
        {
            txn.Status = OnlinePaymentStatus.Failed;
            await _db.SaveChangesAsync(ct);
            return Failures.Validation<InitiatePaymentResponse>("Could not start the payment. Please try again later.");
        }

        txn.ProviderSessionId = init.SessionId;
        await _db.SaveChangesAsync(ct);

        return Result<InitiatePaymentResponse>.Success(new InitiatePaymentResponse(
            reference, init.CheckoutUrl, request.Provider, amount, currency, minor / 100m));
    }

    // ---------- Confirm a payment (anonymous callers: redirect, IPN, webhook) ----------

    public async Task<Result<OnlinePaymentOutcome>> CompleteAsync(
        PaymentProvider provider, string reference, string? validationId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reference) || reference.Length > 64 ||
            !_gateways.TryGetValue(provider, out var gateway))
        {
            return Failures.NotFound<OnlinePaymentOutcome>("Payment");
        }

        // No logged-in user here, so the tenant filter is bypassed on purpose
        var txn = await _db.PaymentTransactions.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(t => t.Reference == reference && t.Provider == provider, ct);

        if (txn is null) return Failures.NotFound<OnlinePaymentOutcome>("Payment");

        if (txn.Status == OnlinePaymentStatus.Succeeded)
            return Result<OnlinePaymentOutcome>.Success(new OnlinePaymentOutcome(reference, OnlinePaymentStatus.Succeeded));

        if (txn.Status == OnlinePaymentStatus.Failed)
            return Result<OnlinePaymentOutcome>.Failure("payment_failed", "This payment attempt failed.");

        // Never trust the caller: ask the gateway server directly
        var verification = await gateway.VerifyAsync(
            new GatewayVerifyRequest(reference, txn.ProviderSessionId, validationId), ct);

        switch (verification.Outcome)
        {
            case VerifyOutcome.Pending:
                return Result<OnlinePaymentOutcome>.Success(new OnlinePaymentOutcome(reference, OnlinePaymentStatus.Pending));

            case VerifyOutcome.Failed:
                // The transaction is deliberately NOT marked failed here: a stranger could call our
                // callback with a fake value for someone else's reference and block a real payment.
                return Result<OnlinePaymentOutcome>.Failure("payment_failed", "Payment was not confirmed by the gateway.");
        }

        // Paid: amount and currency must match exactly what we asked for
        if (verification.AmountMinor != txn.ChargeAmountMinor ||
            !string.Equals(verification.Currency, txn.ChargeCurrency, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogError(
                "Amount mismatch for {Reference}: expected {ExpectedMinor} {ExpectedCurrency}, got {ActualMinor} {ActualCurrency}",
                reference, txn.ChargeAmountMinor, txn.ChargeCurrency, verification.AmountMinor, verification.Currency);

            return Result<OnlinePaymentOutcome>.Failure("payment_failed", "Paid amount does not match.");
        }

        return await FinalizeAsync(txn, verification.ProviderTransactionId, ct);
    }

    private async Task<Result<OnlinePaymentOutcome>> FinalizeAsync(
        PaymentTransaction txn, string? providerTransactionId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({txn.FeeId.ToString()}))", ct);

        var payment = new Payment
        {
            OrganizationId = txn.OrganizationId, // set explicitly: there is no logged-in user in a callback
            FeeId = txn.FeeId,
            Amount = txn.Amount,
            Method = txn.Provider == PaymentProvider.Stripe ? PaymentMethod.Stripe : PaymentMethod.SslCommerz,
            TransactionId = providerTransactionId,
            PaidOn = BdTime.Today,
            ReceivedBy = null,
            ReceiptNo = ReceiptNumber.Generate()
        };

        var now = DateTime.UtcNow;

        // Atomic claim: only ONE of the parallel callers can flip Pending to Succeeded
        var claimed = await _db.PaymentTransactions.IgnoreQueryFilters()
            .Where(t => t.Id == txn.Id && t.Status == OnlinePaymentStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Status, OnlinePaymentStatus.Succeeded)
                .SetProperty(t => t.CompletedAt, now)
                .SetProperty(t => t.ProviderTransactionId, providerTransactionId)
                .SetProperty(t => t.PaymentId, payment.Id), ct);

        if (claimed == 0)
        {
            await tx.RollbackAsync(ct);
            return Result<OnlinePaymentOutcome>.Success(new OnlinePaymentOutcome(txn.Reference, OnlinePaymentStatus.Succeeded));
        }

        _db.Payments.Add(payment);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await _notifications.QueuePaymentReceiptAsync(payment.Id, ct);
        
        _logger.LogInformation("Online payment {Reference} recorded as receipt {ReceiptNo}", txn.Reference, payment.ReceiptNo);
        return Result<OnlinePaymentOutcome>.Success(new OnlinePaymentOutcome(txn.Reference, OnlinePaymentStatus.Succeeded));
    }

    // ---------- Status ----------

    public async Task<Result<OnlinePaymentStatusDto>> GetStatusAsync(string reference, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<OnlinePaymentStatusDto>();

        // Bypasses the tenant filter because students and guardians have no workspace token.
        // Access is decided below: the person who started it, or staff of the same institution.
        var txn = await _db.PaymentTransactions.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.Reference == reference)
            .Select(t => new { t.Reference, t.Status, t.Amount, t.FeeId, t.PaymentId, t.InitiatedBy, t.OrganizationId })
            .FirstOrDefaultAsync(ct);

        if (txn is null) return Failures.NotFound<OnlinePaymentStatusDto>("Payment");

        var isStaff = _currentUser.Role is nameof(UserRole.Owner) or nameof(UserRole.Accountant)
            && txn.OrganizationId == _currentUser.OrganizationId;

        if (!isStaff && txn.InitiatedBy != userId) return Failures.NotFound<OnlinePaymentStatusDto>("Payment");

        string? receiptNo = null;
        if (txn.PaymentId is { } paymentId)
        {
            receiptNo = await _db.Payments.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.Id == paymentId)
                .Select(p => p.ReceiptNo)
                .FirstOrDefaultAsync(ct);
        }

        return Result<OnlinePaymentStatusDto>.Success(
            new OnlinePaymentStatusDto(txn.Reference, txn.Status, txn.Amount, txn.FeeId, receiptNo));
    }
}