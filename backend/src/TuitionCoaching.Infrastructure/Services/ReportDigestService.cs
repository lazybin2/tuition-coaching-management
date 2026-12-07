using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Engagement;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Engagement;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class ReportDigestService : IReportDigestService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly DigestBuilder _digest;

    public ReportDigestService(AppDbContext db, ICurrentUserService currentUser, DigestBuilder digest)
    {
        _db = db;
        _currentUser = currentUser;
        _digest = digest;
    }

    private bool IsTeacher => _currentUser.Role == nameof(UserRole.Teacher);

    // Tenant filter is automatic. A teacher sees only their own batches.
    private IQueryable<Batch> ScopedBatches()
    {
        var q = _db.Batches.AsQueryable();

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(b => b.TeacherId == uid);
        }

        return q;
    }

    public async Task<Result<ReportScheduleDto>> GetScheduleAsync(Guid batchId, CancellationToken ct)
    {
        if (!await ScopedBatches().AsNoTracking().AnyAsync(b => b.Id == batchId, ct))
            return Failures.NotFound<ReportScheduleDto>("Batch");

        var schedule = await _db.ReportSchedules.AsNoTracking().FirstOrDefaultAsync(s => s.BatchId == batchId, ct);

        return Result<ReportScheduleDto>.Success(schedule is null
            ? new ReportScheduleDto(batchId, ReportScheduleMode.Manual, null, null, true, true)
            : ToDto(schedule));
    }

    public async Task<Result<ReportScheduleDto>> SaveScheduleAsync(
        Guid batchId, ReportScheduleRequest request, CancellationToken ct)
    {
        var batch = await ScopedBatches().AsNoTracking()
            .Where(b => b.Id == batchId)
            .Select(b => new { b.Id, b.OrganizationId })
            .FirstOrDefaultAsync(ct);

        if (batch is null) return Failures.NotFound<ReportScheduleDto>("Batch");

        var today = BdTime.Today;
        var everyNDays = request.Mode == ReportScheduleMode.EveryNDays;

        var schedule = await _db.ReportSchedules.FirstOrDefaultAsync(s => s.BatchId == batchId, ct);

        if (schedule is null)
        {
            schedule = new ReportSchedule { OrganizationId = batch.OrganizationId, BatchId = batchId };
            _db.ReportSchedules.Add(schedule);
        }

        schedule.Mode = request.Mode;
        schedule.EveryDays = everyNDays ? request.EveryDays : null;
        schedule.NextSendDate = everyNDays ? request.StartDate ?? today.AddDays(request.EveryDays!.Value) : null;
        schedule.SendEmail = request.SendEmail;
        schedule.SendInApp = request.SendInApp;

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Failures.Conflict<ReportScheduleDto>("The schedule was changed by another request. Please try again.");
        }

        return Result<ReportScheduleDto>.Success(ToDto(schedule));
    }

    public async Task<Result<DigestResult>> SendAsync(Guid batchId, SendDigestRequest request, CancellationToken ct)
    {
        var batch = await ScopedBatches().AsNoTracking()
            .Where(b => b.Id == batchId)
            .Select(b => new { b.Id, b.IsActive })
            .FirstOrDefaultAsync(ct);

        if (batch is null) return Failures.NotFound<DigestResult>("Batch");
        if (!batch.IsActive) return Failures.Validation<DigestResult>("Batch is not active.");

        var roster = await _db.Enrollments.AsNoTracking()
            .Where(e => e.BatchId == batchId && e.IsActive && e.Student.IsActive)
            .Select(e => e.StudentId)
            .Take(500)
            .ToListAsync(ct);

        var target = request.StudentIds is { Count: > 0 } ? request.StudentIds : roster;

        // Access is checked here: every student must be enrolled in this batch of this workspace
        if (target.Any(id => !roster.Contains(id)))
            return Failures.Validation<DigestResult>("Some students are not actively enrolled in this batch.");

        var flags = await _db.ReportSchedules.AsNoTracking()
            .Where(s => s.BatchId == batchId)
            .Select(s => new { s.SendEmail, s.SendInApp })
            .FirstOrDefaultAsync(ct);

        var today = BdTime.Today;

        var result = await _digest.SendAsync(
            batchId, target, today.AddDays(-(request.Days - 1)), today,
            flags?.SendEmail ?? true, flags?.SendInApp ?? true, ct);

        return Result<DigestResult>.Success(result);
    }

    private static ReportScheduleDto ToDto(ReportSchedule s)
        => new(s.BatchId, s.Mode, s.EveryDays, s.NextSendDate, s.SendEmail, s.SendInApp);
}