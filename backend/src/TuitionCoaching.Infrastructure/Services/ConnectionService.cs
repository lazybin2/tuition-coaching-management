using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Connections;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Identity;
using TuitionCoaching.Infrastructure.Payments;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class ConnectionService : IConnectionService
{
    private const int MaxGuardiansPerStudent = 5;

    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ICurrentUserService _currentUser;
    private readonly PaymentSettings _app;

    public ConnectionService(
        AppDbContext db, UserManager<ApplicationUser> users, ICurrentUserService currentUser,
        IOptions<PaymentSettings> app)
    {
        _db = db;
        _users = users;
        _currentUser = currentUser;
        _app = app.Value;
    }

    // Tenant filter is automatic. A teacher can additionally reach only students of their own batches.
    private IQueryable<Student> ScopedStudents()
    {
        var q = _db.Students.AsQueryable();

        if (_currentUser.Role == nameof(UserRole.Teacher))
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(s => s.Enrollments.Any(e => e.IsActive && e.Batch.TeacherId == uid));
        }

        return q;
    }

    // =====================================================================
    // Teacher / Owner / Staff
    // =====================================================================

    public async Task<Result<ConnectionSearchResult>> SearchAsync(string email, ConnectionKind kind, CancellationToken ct)
    {
        var user = await FindTargetAsync(email, kind);
        if (user is null) return Failures.NotFound<ConnectionSearchResult>("Account");

        return Result<ConnectionSearchResult>.Success(
            new ConnectionSearchResult(user.Id, user.Name, user.PhotoUrl, kind));
    }

    public async Task<Result<ConnectionDto>> RequestAsync(Guid studentId, ConnectionRequestInput request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId || _currentUser.UserId is not { } me)
            return Failures.Forbidden<ConnectionDto>();

        var student = await ScopedStudents().AsNoTracking()
            .Where(s => s.Id == studentId)
            .Select(s => new { s.Id, s.Name, s.UserId, s.IsActive })
            .FirstOrDefaultAsync(ct);

        if (student is null) return Failures.NotFound<ConnectionDto>("Student");
        if (!student.IsActive) return Failures.Validation<ConnectionDto>("This student is not active.");

        var target = await FindTargetAsync(request.Email, request.Kind);
        if (target is null) return Failures.NotFound<ConnectionDto>("Account");

        var kind = request.Kind;

        if (kind == ConnectionKind.Student)
        {
            if (student.UserId is not null)
                return Failures.Conflict<ConnectionDto>("This student already has an account connected.");

            var other = await _db.ConnectionRequests.AnyAsync(c =>
                c.StudentId == studentId && c.Kind == ConnectionKind.Student && c.TargetUserId != target.Id
                && (c.Status == ConnectionStatus.Pending || c.Status == ConnectionStatus.Accepted), ct);

            if (other) return Failures.Conflict<ConnectionDto>("Another student account is already requested.");
        }
        else
        {
            var count = await _db.ConnectionRequests.CountAsync(c =>
                c.StudentId == studentId && c.Kind == ConnectionKind.Guardian
                && (c.Status == ConnectionStatus.Pending || c.Status == ConnectionStatus.Accepted), ct);

            if (count >= MaxGuardiansPerStudent)
                return Failures.Validation<ConnectionDto>($"At most {MaxGuardiansPerStudent} guardians can be connected.");
        }

        var link = await _db.ConnectionRequests.FirstOrDefaultAsync(c =>
            c.StudentId == studentId && c.TargetUserId == target.Id && c.Kind == kind, ct);

        if (link is not null)
        {
            if (link.Status == ConnectionStatus.Accepted)
                return Failures.Conflict<ConnectionDto>("This person is already connected.");
            if (link.Status == ConnectionStatus.Pending)
                return Failures.Conflict<ConnectionDto>("A request is already waiting for this person.");

            // Declined or removed earlier: ask again using the same row
            link.Status = ConnectionStatus.Pending;
            link.RequestedBy = me;
            link.RespondedAt = null;
        }
        else
        {
            link = new ConnectionRequest
            {
                StudentId = studentId,
                TargetUserId = target.Id,
                Kind = kind,
                RequestedBy = me
            };
            _db.ConnectionRequests.Add(link);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A parallel request created the same row
            return Failures.Conflict<ConnectionDto>("A request already exists for this person.");
        }

        await QueueRequestEmailAsync(link, target, student.Name, orgId, ct);

        return Result<ConnectionDto>.Success(new ConnectionDto(
            link.Id, link.Kind, link.Status, studentId, student.Name,
            target.Id, target.Name, target.PhotoUrl, link.CreatedAt, link.RespondedAt));
    }

    public async Task<Result<IReadOnlyList<ConnectionDto>>> ListForStudentAsync(Guid studentId, CancellationToken ct)
    {
        var student = await ScopedStudents().AsNoTracking()
            .Where(s => s.Id == studentId)
            .Select(s => new { s.Name })
            .FirstOrDefaultAsync(ct);

        if (student is null) return Failures.NotFound<IReadOnlyList<ConnectionDto>>("Student");

        var rows = await _db.ConnectionRequests.AsNoTracking()
            .Where(c => c.StudentId == studentId)
            .Join(_db.Users, c => c.TargetUserId, u => u.Id, (c, u) => new
            {
                c.Id, c.Kind, c.Status, c.StudentId, c.TargetUserId,
                TargetName = u.Name, TargetPhoto = u.PhotoUrl, c.CreatedAt, c.RespondedAt
            })
            .OrderByDescending(x => x.CreatedAt)
            .Take(50)
            .ToListAsync(ct);

        IReadOnlyList<ConnectionDto> items = rows
            .Select(r => new ConnectionDto(
                r.Id, r.Kind, r.Status, r.StudentId, student.Name,
                r.TargetUserId, r.TargetName, r.TargetPhoto, r.CreatedAt, r.RespondedAt))
            .ToList();

        return Result<IReadOnlyList<ConnectionDto>>.Success(items);
    }

    public async Task<Result<bool>> RevokeAsync(Guid connectionId, CancellationToken ct)
    {
        // Tenant filter is automatic: another institution's connection is "not found"
        var link = await _db.ConnectionRequests.AsNoTracking()
            .Where(c => c.Id == connectionId)
            .Select(c => new { c.Id, c.StudentId, c.TargetUserId, c.Kind, c.Status })
            .FirstOrDefaultAsync(ct);

        if (link is null || !await ScopedStudents().AnyAsync(s => s.Id == link.StudentId, ct))
            return Failures.NotFound<bool>("Connection");

        if (link.Status is not (ConnectionStatus.Pending or ConnectionStatus.Accepted))
            return Failures.Conflict<bool>("This connection is already closed.");

        await CloseAsync(link.Id, link.StudentId, link.TargetUserId, link.Kind, link.Status, ConnectionStatus.Revoked, ct);
        return Result<bool>.Success(true);
    }

    // =====================================================================
    // Student / Guardian
    // =====================================================================

    public async Task<Result<IReadOnlyList<MyConnectionDto>>> ListMineAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<IReadOnlyList<MyConnectionDto>>();

        // The person has no workspace token, so the tenant filter is bypassed.
        // The TargetUserId condition is what limits the rows to this person.
        IReadOnlyList<MyConnectionDto> items = await _db.ConnectionRequests.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.TargetUserId == userId
                && (c.Status == ConnectionStatus.Pending || c.Status == ConnectionStatus.Accepted))
            .OrderByDescending(c => c.CreatedAt)
            .Take(100)
            .Select(c => new MyConnectionDto(
                c.Id, c.Kind, c.Status, c.StudentId, c.Student.Name,
                _db.Organizations.Where(o => o.Id == c.OrganizationId).Select(o => o.Name).FirstOrDefault() ?? string.Empty,
                c.CreatedAt))
            .ToListAsync(ct);

        return Result<IReadOnlyList<MyConnectionDto>>.Success(items);
    }

    public async Task<Result<bool>> AcceptAsync(Guid connectionId, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<bool>();

        var link = await _db.ConnectionRequests.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == connectionId && c.TargetUserId == userId)
            .Select(c => new { c.Id, c.StudentId, c.OrganizationId, c.Kind, c.Status })
            .FirstOrDefaultAsync(ct);

        if (link is null) return Failures.NotFound<bool>("Request");
        if (link.Status != ConnectionStatus.Pending) return Failures.Conflict<bool>("This request is no longer waiting.");

        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.EmailConfirmed || !MatchesKind(user, link.Kind))
            return Failures.Forbidden<bool>("This account cannot accept this request.");

        var studentActive = await _db.Students.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(s => s.Id == link.StudentId && s.IsActive, ct);

        if (!studentActive) return Failures.Validation<bool>("This student is not active.");

        // The status change and the actual connection are saved together or not at all
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var now = DateTime.UtcNow;

        // Atomic claim: if two taps race, only one wins
        var claimed = await _db.ConnectionRequests.IgnoreQueryFilters()
            .Where(c => c.Id == link.Id && c.TargetUserId == userId && c.Status == ConnectionStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, ConnectionStatus.Accepted)
                .SetProperty(c => c.RespondedAt, (DateTime?)now), ct);

        if (claimed == 0)
        {
            await tx.RollbackAsync(ct);
            return Failures.Conflict<bool>("This request is no longer waiting.");
        }

        if (link.Kind == ConnectionKind.Student)
        {
            // Only an unconnected student record can be claimed
            var linked = await _db.Students.IgnoreQueryFilters()
                .Where(s => s.Id == link.StudentId && s.UserId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UserId, (Guid?)userId), ct);

            if (linked == 0)
            {
                await tx.RollbackAsync(ct);
                return Failures.Conflict<bool>("This student already has an account connected.");
            }
        }
        else
        {
            var exists = await _db.StudentGuardians.IgnoreQueryFilters()
                .AnyAsync(g => g.StudentId == link.StudentId && g.GuardianUserId == userId, ct);

            if (!exists)
            {
                // OrganizationId is set by hand: this person has no workspace in the token
                _db.StudentGuardians.Add(new StudentGuardian
                {
                    OrganizationId = link.OrganizationId,
                    StudentId = link.StudentId,
                    GuardianUserId = userId
                });

                try
                {
                    await _db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    await tx.RollbackAsync(ct);
                    return Failures.Conflict<bool>("This connection already exists.");
                }
            }
        }

        await tx.CommitAsync(ct);
        return Result<bool>.Success(true);
    }

    public async Task<Result<bool>> DeclineAsync(Guid connectionId, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<bool>();

        var now = DateTime.UtcNow;
        var updated = await _db.ConnectionRequests.IgnoreQueryFilters()
            .Where(c => c.Id == connectionId && c.TargetUserId == userId && c.Status == ConnectionStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, ConnectionStatus.Declined)
                .SetProperty(c => c.RespondedAt, (DateTime?)now), ct);

        return updated == 0 ? Failures.NotFound<bool>("Request") : Result<bool>.Success(true);
    }

    // The accepted person disconnects themselves
    public async Task<Result<bool>> LeaveAsync(Guid connectionId, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<bool>();

        var link = await _db.ConnectionRequests.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == connectionId && c.TargetUserId == userId && c.Status == ConnectionStatus.Accepted)
            .Select(c => new { c.Id, c.StudentId, c.TargetUserId, c.Kind })
            .FirstOrDefaultAsync(ct);

        if (link is null) return Failures.NotFound<bool>("Connection");

        await CloseAsync(link.Id, link.StudentId, link.TargetUserId, link.Kind,
            ConnectionStatus.Accepted, ConnectionStatus.Revoked, ct);

        return Result<bool>.Success(true);
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    // Only a verified, active account of the right type can be found. Anything else looks "not found".
    private async Task<ApplicationUser?> FindTargetAsync(string? email, ConnectionKind kind)
    {
        var user = await _users.FindByEmailAsync(EmailHelper.Normalize(email));

        if (user is null || !user.IsActive || !user.EmailConfirmed) return null;
        return MatchesKind(user, kind) ? user : null;
    }

    private static bool MatchesKind(ApplicationUser user, ConnectionKind kind)
        => kind == ConnectionKind.Student
            ? user.AccountType == AccountType.Student
            : user.AccountType == AccountType.Guardian;

    // Closes a connection and removes the access it gave
    private async Task CloseAsync(
        Guid linkId, Guid studentId, Guid targetUserId, ConnectionKind kind,
        ConnectionStatus previous, ConnectionStatus next, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        if (previous == ConnectionStatus.Accepted)
        {
            if (kind == ConnectionKind.Guardian)
            {
                await _db.StudentGuardians.IgnoreQueryFilters()
                    .Where(g => g.StudentId == studentId && g.GuardianUserId == targetUserId)
                    .ExecuteDeleteAsync(ct);
            }
            else
            {
                await _db.Students.IgnoreQueryFilters()
                    .Where(s => s.Id == studentId && s.UserId == targetUserId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.UserId, (Guid?)null), ct);
            }
        }

        var now = DateTime.UtcNow;
        await _db.ConnectionRequests.IgnoreQueryFilters()
            .Where(c => c.Id == linkId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, next)
                .SetProperty(c => c.RespondedAt, (DateTime?)now), ct);

        await tx.CommitAsync(ct);
    }

    // The email only tells the person to open the app. A problem here never breaks the request.
    private async Task QueueRequestEmailAsync(
        ConnectionRequest link, ApplicationUser target, string studentName, Guid orgId, CancellationToken ct)
    {
        Notification? notification = null;

        try
        {
            var institution = await _db.Organizations.AsNoTracking()
                .Where(o => o.Id == orgId)
                .Select(o => o.Name)
                .FirstOrDefaultAsync(ct) ?? string.Empty;

            var role = link.Kind == ConnectionKind.Student ? "শিক্ষার্থী" : "অভিভাবক";

            var body = new StringBuilder()
                .AppendLine($"প্রিয় {target.Name},")
                .AppendLine()
                .AppendLine($"{institution} আপনাকে {studentName}-এর সাথে {role} হিসেবে সংযুক্ত করতে চায়।")
                .AppendLine("গ্রহণ বা প্রত্যাখ্যান করতে app-এ লগইন করে অনুরোধ পাতায় যান:")
                .AppendLine($"{_app.FrontendBaseUrl.TrimEnd('/')}/connections")
                .AppendLine()
                .AppendLine("আপনি এটি আশা না করে থাকলে অনুরোধটি প্রত্যাখ্যান করুন।")
                .ToString();

            notification = new Notification
            {
                OrganizationId = orgId,
                StudentId = link.StudentId,
                Type = NotificationType.ConnectionRequest,
                ToAddress = target.Email ?? string.Empty,
                Subject = "সংযোগের অনুরোধ / Connection request",
                Body = body,
                DedupeKey = $"connection:{link.Id}:{Guid.NewGuid():N}"
            };

            _db.Notifications.Add(notification);
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (notification is not null) _db.Entry(notification).State = EntityState.Detached;
        }
    }
}