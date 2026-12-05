using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Students;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;
using System.Security.Cryptography;

namespace TuitionCoaching.Infrastructure.Services;

public class StudentService : IStudentService
{
    // Translated to SQL: only the needed columns are read
    private static readonly Expression<Func<Student, StudentListItem>> ToListItem = s => new StudentListItem(
        s.Id, s.Name, s.ClassName, s.School, s.GuardianName, s.GuardianPhone, s.AdmissionDate, s.IsActive);

    // Compiled once, used when mapping an entity already in memory
    private static readonly Func<Student, StudentListItem> MapToListItem = ToListItem.Compile();

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public StudentService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    private bool IsTeacher => _currentUser.Role == nameof(UserRole.Teacher);

    // Tenant filter is automatic. Teachers additionally see only students of their own batches.
    private IQueryable<Student> Scoped()
    {
        var q = _db.Students.AsQueryable();

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(s => s.Enrollments.Any(e => e.IsActive && e.Batch.TeacherId == uid));
        }

        return q;
    }

    public async Task<Result<PagedResult<StudentListItem>>> ListAsync(StudentListQuery query, CancellationToken ct)
    {
        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);
        var q = Scoped().AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var pattern = $"%{QueryHelpers.EscapeLike(query.Q.Trim())}%";
            q = q.Where(s =>
                EF.Functions.ILike(s.Name, pattern) ||
                EF.Functions.ILike(s.GuardianName, pattern) ||
                EF.Functions.ILike(s.GuardianPhone, pattern));
        }

        if (!string.IsNullOrWhiteSpace(query.ClassName))
        {
            var className = query.ClassName.Trim();
            q = q.Where(s => s.ClassName == className);
        }

        if (query.IsActive is { } active) q = q.Where(s => s.IsActive == active);

        var total = await q.CountAsync(ct);

        var items = await q
            .OrderBy(s => s.Name).ThenBy(s => s.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(ToListItem)
            .ToListAsync(ct);

        return Result<PagedResult<StudentListItem>>.Success(new PagedResult<StudentListItem>(items, page, pageSize, total));
    }

    public async Task<Result<StudentDetail>> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await Scoped().AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new
            {
                s.Id, s.Name, s.ClassName, s.School, s.GuardianName, s.GuardianPhone,
                s.AdmissionDate, s.IsActive, s.ParentToken, s.GuardianEmail, s.PhotoUrl,
                Enrollments = s.Enrollments
                    .OrderBy(e => e.Batch.Name)
                    .Select(e => new StudentEnrollmentInfo(
                        e.Id, e.BatchId, e.Batch.Name, e.Batch.Subject, e.Discount, e.IsActive))
                    .ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (row is null) return Failures.NotFound<StudentDetail>("Student");

        var detail = new StudentDetail(
            row.Id, row.Name, row.ClassName, row.School, row.GuardianName, row.GuardianPhone,
            row.AdmissionDate, row.IsActive,
            IsTeacher ? null : row.ParentToken,
            row.Enrollments,
            IsTeacher ? null : row.GuardianEmail,
            row.PhotoUrl);

        return Result<StudentDetail>.Success(detail);
    }

    public async Task<Result<StudentListItem>> CreateAsync(StudentRequest request, CancellationToken ct)
    {
        var student = new Student
        {
            Name = request.Name.Trim(),
            ClassName = request.ClassName.Trim(),
            School = string.IsNullOrWhiteSpace(request.School) ? null : request.School.Trim(),
            GuardianName = request.GuardianName.Trim(),
            GuardianPhone = PhoneHelper.Normalize(request.GuardianPhone),
            GuardianEmail = string.IsNullOrWhiteSpace(request.GuardianEmail)
                ? null : request.GuardianEmail.Trim().ToLowerInvariant(),
            AdmissionDate = request.AdmissionDate ?? DateOnly.FromDateTime(DateTime.UtcNow)
        };

        // OrganizationId is stamped automatically in AppDbContext.SaveChangesAsync
        _db.Students.Add(student);
        await _db.SaveChangesAsync(ct);

        return Result<StudentListItem>.Success(MapToListItem(student));
    }

    public async Task<Result<StudentListItem>> UpdateAsync(Guid id, StudentRequest request, CancellationToken ct)
    {
        var student = await Scoped().FirstOrDefaultAsync(s => s.Id == id, ct);
        if (student is null) return Failures.NotFound<StudentListItem>("Student");

        student.Name = request.Name.Trim();
        student.ClassName = request.ClassName.Trim();
        student.School = string.IsNullOrWhiteSpace(request.School) ? null : request.School.Trim();
        student.GuardianName = request.GuardianName.Trim();
        student.GuardianPhone = PhoneHelper.Normalize(request.GuardianPhone);
        student.GuardianEmail = string.IsNullOrWhiteSpace(request.GuardianEmail)
            ? null : request.GuardianEmail.Trim().ToLowerInvariant();
        if (request.AdmissionDate is { } date) student.AdmissionDate = date;

        await _db.SaveChangesAsync(ct);
        return Result<StudentListItem>.Success(MapToListItem(student));
    }

    public async Task<Result<ParentTokenDto>> RegenerateParentTokenAsync(Guid id, CancellationToken ct)
    {
        var student = await Scoped().FirstOrDefaultAsync(s => s.Id == id, ct);
        if (student is null) return Failures.NotFound<ParentTokenDto>("Student");

        // 64 hex characters from a cryptographic random generator
        student.ParentToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        await _db.SaveChangesAsync(ct);

        return Result<ParentTokenDto>.Success(new ParentTokenDto(student.ParentToken));
    }

    // Students are never deleted, only deactivated, so fee and attendance history stays safe
    public async Task<Result<StudentListItem>> SetActiveAsync(Guid id, bool isActive, CancellationToken ct)
    {
        var student = await Scoped().FirstOrDefaultAsync(s => s.Id == id, ct);
        if (student is null) return Failures.NotFound<StudentListItem>("Student");

        student.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return Result<StudentListItem>.Success(MapToListItem(student));
    }
}