using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Enrollments;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class EnrollmentService : IEnrollmentService
{
    private static readonly Expression<Func<Enrollment, EnrollmentDto>> ToDto = e => new EnrollmentDto(
        e.Id, e.StudentId, e.Student.Name, e.Student.ClassName,
        e.BatchId, e.Batch.Name, e.JoinedDate, e.Discount,
        e.Batch.MonthlyFee, e.Batch.MonthlyFee - e.Discount, e.IsActive);

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public EnrollmentService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<EnrollmentDto>> EnrollAsync(EnrollRequest request, CancellationToken ct)
    {
        var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == request.StudentId, ct);
        if (student is null) return Failures.NotFound<EnrollmentDto>("Student");
        if (!student.IsActive) return Failures.Validation<EnrollmentDto>("Student is not active.");

        var batch = await _db.Batches.FirstOrDefaultAsync(b => b.Id == request.BatchId, ct);
        if (batch is null) return Failures.NotFound<EnrollmentDto>("Batch");
        if (!batch.IsActive) return Failures.Validation<EnrollmentDto>("Batch is not active.");

        if (request.Discount > batch.MonthlyFee)
            return Failures.Validation<EnrollmentDto>("Discount cannot be more than the monthly fee.");

        var joined = request.JoinedDate ?? DateOnly.FromDateTime(DateTime.UtcNow);

        var enrollment = await _db.Enrollments
            .FirstOrDefaultAsync(e => e.StudentId == request.StudentId && e.BatchId == request.BatchId, ct);

        if (enrollment is not null)
        {
            if (enrollment.IsActive)
                return Failures.Conflict<EnrollmentDto>("Student is already enrolled in this batch.");

            // Re-joining: reuse the old row so history and unique index stay clean
            enrollment.IsActive = true;
            enrollment.Discount = request.Discount;
            enrollment.JoinedDate = joined;
        }
        else
        {
            enrollment = new Enrollment
            {
                StudentId = request.StudentId,
                BatchId = request.BatchId,
                Discount = request.Discount,
                JoinedDate = joined
            };
            _db.Enrollments.Add(enrollment);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two parallel requests hit the unique (student, batch) index
            return Failures.Conflict<EnrollmentDto>("Student is already enrolled in this batch.");
        }

        return await GetDtoAsync(enrollment.Id, ct);
    }

    public async Task<Result<EnrollmentDto>> UpdateAsync(Guid id, UpdateEnrollmentRequest request, CancellationToken ct)
    {
        var enrollment = await _db.Enrollments.Include(e => e.Batch).FirstOrDefaultAsync(e => e.Id == id, ct);
        if (enrollment is null) return Failures.NotFound<EnrollmentDto>("Enrollment");

        if (request.Discount > enrollment.Batch.MonthlyFee)
            return Failures.Validation<EnrollmentDto>("Discount cannot be more than the monthly fee.");

        enrollment.Discount = request.Discount;
        await _db.SaveChangesAsync(ct);
        return await GetDtoAsync(id, ct);
    }

    // Enrollments are never deleted: old fees must still point to them
    public async Task<Result<EnrollmentDto>> DeactivateAsync(Guid id, CancellationToken ct)
    {
        var enrollment = await _db.Enrollments.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (enrollment is null) return Failures.NotFound<EnrollmentDto>("Enrollment");

        enrollment.IsActive = false;
        await _db.SaveChangesAsync(ct);
        return await GetDtoAsync(id, ct);
    }

    public async Task<Result<PagedResult<EnrollmentDto>>> ListByBatchAsync(
        Guid batchId, EnrollmentListQuery query, CancellationToken ct)
    {
        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        // The batch must exist for this institution, and teachers may only open their own batch
        var batchQuery = _db.Batches.AsNoTracking().Where(b => b.Id == batchId);
        if (_currentUser.Role == nameof(UserRole.Teacher))
        {
            if (_currentUser.UserId is not { } uid) return Failures.Forbidden<PagedResult<EnrollmentDto>>();
            batchQuery = batchQuery.Where(b => b.TeacherId == uid);
        }

        if (!await batchQuery.AnyAsync(ct)) return Failures.NotFound<PagedResult<EnrollmentDto>>("Batch");

        var q = _db.Enrollments.AsNoTracking().Where(e => e.BatchId == batchId);
        if (query.IsActive is { } active) q = q.Where(e => e.IsActive == active);

        var total = await q.CountAsync(ct);

        var items = await q
            .OrderBy(e => e.Student.Name).ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(ToDto)
            .ToListAsync(ct);

        return Result<PagedResult<EnrollmentDto>>.Success(new PagedResult<EnrollmentDto>(items, page, pageSize, total));
    }

    private async Task<Result<EnrollmentDto>> GetDtoAsync(Guid id, CancellationToken ct)
    {
        var dto = await _db.Enrollments.AsNoTracking().Where(e => e.Id == id).Select(ToDto).FirstOrDefaultAsync(ct);
        return dto is null
            ? Failures.NotFound<EnrollmentDto>("Enrollment")
            : Result<EnrollmentDto>.Success(dto);
    }
}