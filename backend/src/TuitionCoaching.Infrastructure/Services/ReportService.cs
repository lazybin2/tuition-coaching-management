using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Reports;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class ReportService : IReportService
{
    private const int MaxColumnsPerBatch = 20;
    private const int MaxStudents = 500;
    private const int TeacherBackDays = 90;
    private const int GuardianBackDays = 6;
    private const int MaxRangeDays = 92;

    private static readonly string[] Reserved = { "homework", "study", "remark", "date" };

    private sealed record BatchInfo(Guid Id, string Name, Guid OrganizationId, bool IsActive);
    private sealed record Person(Guid Id, string Name);
    private sealed record ColumnInfo(Guid Id, string Name, ReportColumnType Type, bool GuardianCanEdit);

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public ReportService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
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

    private Task<BatchInfo?> FindBatchAsync(Guid batchId, CancellationToken ct)
        => ScopedBatches().AsNoTracking()
            .Where(b => b.Id == batchId)
            .Select(b => new BatchInfo(b.Id, b.Name, b.OrganizationId, b.IsActive))
            .FirstOrDefaultAsync(ct);

    // =====================================================================
    // Columns
    // =====================================================================

    public async Task<Result<IReadOnlyList<ColumnDto>>> ListColumnsAsync(Guid batchId, CancellationToken ct)
    {
        if (await FindBatchAsync(batchId, ct) is null)
            return Failures.NotFound<IReadOnlyList<ColumnDto>>("Batch");

        IReadOnlyList<ColumnDto> items = await _db.ReportColumns.AsNoTracking()
            .Where(c => c.BatchId == batchId)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new ColumnDto(c.Id, c.Name, c.Type, c.GuardianCanEdit, c.IsActive, c.SortOrder))
            .ToListAsync(ct);

        return Result<IReadOnlyList<ColumnDto>>.Success(items);
    }

    public async Task<Result<ColumnDto>> CreateColumnAsync(Guid batchId, CreateColumnRequest request, CancellationToken ct)
    {
        var batch = await FindBatchAsync(batchId, ct);
        if (batch is null) return Failures.NotFound<ColumnDto>("Batch");

        var name = request.Name.Trim();
        var key = name.ToLowerInvariant();

        if (Reserved.Contains(key))
            return Failures.Validation<ColumnDto>("This name is already built in (Homework, Study, Remark, Date).");

        if (await _db.ReportColumns.CountAsync(c => c.BatchId == batchId, ct) >= MaxColumnsPerBatch)
            return Failures.Validation<ColumnDto>($"A batch can have at most {MaxColumnsPerBatch} columns.");

        if (await _db.ReportColumns.AnyAsync(c => c.BatchId == batchId && c.NameKey == key, ct))
            return Failures.Conflict<ColumnDto>("A column with this name already exists (it may be inactive).");

        var maxSort = await _db.ReportColumns.Where(c => c.BatchId == batchId)
            .MaxAsync(c => (int?)c.SortOrder, ct) ?? 0;

        var column = new ReportColumn
        {
            OrganizationId = batch.OrganizationId,
            BatchId = batchId,
            Name = name,
            NameKey = key,
            Type = request.Type,
            GuardianCanEdit = request.GuardianCanEdit,
            SortOrder = maxSort + 1
        };

        _db.ReportColumns.Add(column);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Failures.Conflict<ColumnDto>("A column with this name already exists.");
        }

        return Result<ColumnDto>.Success(ToColumnDto(column));
    }

    public async Task<Result<ColumnDto>> UpdateColumnAsync(Guid columnId, UpdateColumnRequest request, CancellationToken ct)
    {
        var column = await _db.ReportColumns.FirstOrDefaultAsync(c => c.Id == columnId, ct);
        if (column is null || await FindBatchAsync(column.BatchId, ct) is null)
            return Failures.NotFound<ColumnDto>("Column");

        var name = request.Name.Trim();
        var key = name.ToLowerInvariant();

        if (Reserved.Contains(key))
            return Failures.Validation<ColumnDto>("This name is already built in (Homework, Study, Remark, Date).");

        if (key != column.NameKey &&
            await _db.ReportColumns.AnyAsync(c => c.BatchId == column.BatchId && c.NameKey == key, ct))
            return Failures.Conflict<ColumnDto>("A column with this name already exists.");

        // The type is fixed: stored values would no longer make sense
        column.Name = name;
        column.NameKey = key;
        column.GuardianCanEdit = request.GuardianCanEdit;
        column.IsActive = request.IsActive;
        column.SortOrder = request.SortOrder;

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Failures.Conflict<ColumnDto>("A column with this name already exists.");
        }

        return Result<ColumnDto>.Success(ToColumnDto(column));
    }

    // =====================================================================
    // Day sheet, save, bulk
    // =====================================================================

    public async Task<Result<ReportBoard>> GetBoardAsync(Guid batchId, DateOnly? dateInput, CancellationToken ct)
    {
        var batch = await FindBatchAsync(batchId, ct);
        if (batch is null) return Failures.NotFound<ReportBoard>("Batch");

        var date = dateInput ?? BdTime.Today;
        var error = CheckTeacherDate(date);
        if (error is not null) return Failures.Validation<ReportBoard>(error);

        return Result<ReportBoard>.Success(await BuildBoardAsync(batch, date, ct));
    }

    public async Task<Result<ReportBoard>> SaveAsync(Guid batchId, SaveReportsRequest request, CancellationToken ct)
    {
        var batch = await FindBatchAsync(batchId, ct);
        if (batch is null) return Failures.NotFound<ReportBoard>("Batch");
        if (!batch.IsActive) return Failures.Validation<ReportBoard>("Batch is not active.");

        var dateError = CheckTeacherDate(request.Date);
        if (dateError is not null) return Failures.Validation<ReportBoard>(dateError);

        var enrolled = (await EnrolledAsync(batchId, ct)).Select(p => p.Id).ToHashSet();
        var columns = await ActiveColumnsAsync(batchId, ct);

        foreach (var entry in request.Entries)
        {
            if (!enrolled.Contains(entry.StudentId))
                return Failures.Validation<ReportBoard>("Some students are not actively enrolled in this batch.");

            var problem = CheckValues(entry.Values, columns, guardian: false);
            if (problem is not null) return Failures.Validation<ReportBoard>(problem);
        }

        var ids = request.Entries.Select(e => e.StudentId).ToList();

        // One query loads all existing reports of that day, no query per student
        var existing = await _db.DailyReports
            .Include(r => r.Values)
            .Where(r => r.BatchId == batchId && r.Date == request.Date && ids.Contains(r.StudentId))
            .ToDictionaryAsync(r => r.StudentId, ct);

        var now = DateTime.UtcNow;
        var userId = _currentUser.UserId;

        foreach (var entry in request.Entries)
        {
            var remark = string.IsNullOrWhiteSpace(entry.Remark) ? null : entry.Remark.Trim();

            if (existing.TryGetValue(entry.StudentId, out var report))
            {
                report.HomeworkDone = entry.HomeworkDone;
                report.StudyDone = entry.StudyDone;
                report.Remark = remark;
                report.TeacherFilledAt = now;
                report.FilledBy = userId;
                ApplyValues(report, false, entry.Values, batch.OrganizationId, byGuardian: false);
            }
            else
            {
                var created = new DailyReport
                {
                    OrganizationId = batch.OrganizationId,
                    BatchId = batchId,
                    StudentId = entry.StudentId,
                    Date = request.Date,
                    HomeworkDone = entry.HomeworkDone,
                    StudyDone = entry.StudyDone,
                    Remark = remark,
                    TeacherFilledAt = now,
                    FilledBy = userId
                };

                ApplyValues(created, true, entry.Values, batch.OrganizationId, byGuardian: false);
                _db.DailyReports.Add(created);
            }
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A parallel request saved the same (batch, student, date)
            return Failures.Conflict<ReportBoard>("The report was changed by another request. Please reload and try again.");
        }

        _db.ChangeTracker.Clear();
        return Result<ReportBoard>.Success(await BuildBoardAsync(batch, request.Date, ct));
    }

    public async Task<Result<BulkReportResult>> BulkAsync(Guid batchId, BulkReportRequest request, CancellationToken ct)
    {
        var batch = await FindBatchAsync(batchId, ct);
        if (batch is null) return Failures.NotFound<BulkReportResult>("Batch");
        if (!batch.IsActive) return Failures.Validation<BulkReportResult>("Batch is not active.");

        var dateError = CheckTeacherDate(request.Date);
        if (dateError is not null) return Failures.Validation<BulkReportResult>(dateError);

        var people = await EnrolledAsync(batchId, ct);
        var enrolled = people.Select(p => p.Id).ToHashSet();

        var exceptions = (request.Exceptions ?? new List<BulkReportException>()).ToDictionary(e => e.StudentId);
        if (exceptions.Keys.Any(id => !enrolled.Contains(id)))
            return Failures.Validation<BulkReportResult>("Some exceptions are not actively enrolled in this batch.");

        var columns = await ActiveColumnsAsync(batchId, ct);
        var problem = CheckValues(request.ColumnDefaults, columns, guardian: false);
        if (problem is not null) return Failures.Validation<BulkReportResult>(problem);

        var existing = await _db.DailyReports
            .Include(r => r.Values)
            .Where(r => r.BatchId == batchId && r.Date == request.Date)
            .ToDictionaryAsync(r => r.StudentId, ct);

        var now = DateTime.UtcNow;
        var userId = _currentUser.UserId;
        var created = 0;
        var updated = 0;
        var skipped = 0;

        foreach (var person in people)
        {
            existing.TryGetValue(person.Id, out var report);

            if (report?.TeacherFilledAt is not null && !request.Overwrite)
            {
                skipped++;
                continue;
            }

            exceptions.TryGetValue(person.Id, out var exception);

            var homework = exception?.HomeworkDone ?? request.HomeworkDone;
            var study = exception?.StudyDone ?? request.StudyDone;
            var remark = string.IsNullOrWhiteSpace(exception?.Remark) ? null : exception!.Remark!.Trim();

            if (report is null)
            {
                var row = new DailyReport
                {
                    OrganizationId = batch.OrganizationId,
                    BatchId = batchId,
                    StudentId = person.Id,
                    Date = request.Date,
                    HomeworkDone = homework,
                    StudyDone = study,
                    Remark = remark,
                    TeacherFilledAt = now,
                    FilledBy = userId
                };

                ApplyValues(row, true, request.ColumnDefaults, batch.OrganizationId, byGuardian: false);
                _db.DailyReports.Add(row);
                created++;
            }
            else
            {
                report.HomeworkDone = homework;
                report.StudyDone = study;
                report.Remark = remark;
                report.TeacherFilledAt = now;
                report.FilledBy = userId;
                ApplyValues(report, false, request.ColumnDefaults, batch.OrganizationId, byGuardian: false);
                updated++;
            }
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Failures.Conflict<BulkReportResult>("Reports were changed by another request. Please try again.");
        }

        return Result<BulkReportResult>.Success(new BulkReportResult(request.Date, created, updated, skipped));
    }

    public async Task<Result<IReadOnlyList<UnfilledBatch>>> GetUnfilledAsync(
        DateOnly? dateInput, bool onlyScheduled, CancellationToken ct)
    {
        var date = dateInput ?? BdTime.Today;
        var error = CheckTeacherDate(date);
        if (error is not null) return Failures.Validation<IReadOnlyList<UnfilledBatch>>(error);

        var batchQuery = ScopedBatches().AsNoTracking().Where(b => b.IsActive);

        if (onlyScheduled)
        {
            var key = DayKey(date.DayOfWeek);
            batchQuery = batchQuery.Where(b => b.Days.Contains(key));
        }

        var batches = await batchQuery.OrderBy(b => b.Name)
            .Select(b => new { b.Id, b.Name })
            .Take(100)
            .ToListAsync(ct);

        if (batches.Count == 0)
            return Result<IReadOnlyList<UnfilledBatch>>.Success(Array.Empty<UnfilledBatch>());

        var batchIds = batches.Select(b => b.Id).ToList();

        // Two queries for all batches together
        var roster = await _db.Enrollments.AsNoTracking()
            .Where(e => batchIds.Contains(e.BatchId) && e.IsActive && e.Student.IsActive)
            .OrderBy(e => e.Student.Name)
            .Select(e => new { e.BatchId, e.StudentId, e.Student.Name })
            .ToListAsync(ct);

        var filled = (await _db.DailyReports.AsNoTracking()
                .Where(r => batchIds.Contains(r.BatchId) && r.Date == date && r.TeacherFilledAt != null)
                .Select(r => new { r.BatchId, r.StudentId })
                .ToListAsync(ct))
            .Select(x => (x.BatchId, x.StudentId))
            .ToHashSet();

        var items = new List<UnfilledBatch>();

        foreach (var batch in batches)
        {
            var students = roster.Where(r => r.BatchId == batch.Id).ToList();
            if (students.Count == 0) continue;

            var missing = students
                .Where(s => !filled.Contains((batch.Id, s.StudentId)))
                .Select(s => new UnfilledStudent(s.StudentId, s.Name))
                .ToList();

            items.Add(new UnfilledBatch(batch.Id, batch.Name, students.Count, missing.Count, missing));
        }

        return Result<IReadOnlyList<UnfilledBatch>>.Success(items);
    }

    // =====================================================================
    // Student view (staff, student, guardian)
    // =====================================================================

    public async Task<Result<StudentReportView>> GetForStaffAsync(Guid studentId, ReportRangeQuery query, CancellationToken ct)
    {
        var range = NormalizeRange(query);
        if (range.Error is not null) return Failures.Validation<StudentReportView>(range.Error);

        Guid? teacherId = null;

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return Failures.Forbidden<StudentReportView>();
            teacherId = uid;
        }

        return await BuildViewAsync(studentId, range.From, range.To, ignoreFilters: false, teacherId, ct);
    }

    // Students and guardians have no workspace in their token, so the tenant filter is bypassed
    // ON PURPOSE below. The rows are limited by the person's own connection instead.
    public async Task<Result<StudentReportView>> GetMineAsync(Guid studentId, ReportRangeQuery query, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<StudentReportView>();

        var range = NormalizeRange(query);
        if (range.Error is not null) return Failures.Validation<StudentReportView>(range.Error);

        var owned = await _db.Students.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(s => s.Id == studentId && s.UserId == userId && s.IsActive, ct);

        return owned
            ? await BuildViewAsync(studentId, range.From, range.To, true, null, ct)
            : Failures.NotFound<StudentReportView>("Student");
    }

    public async Task<Result<StudentReportView>> GetChildAsync(Guid studentId, ReportRangeQuery query, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<StudentReportView>();

        var range = NormalizeRange(query);
        if (range.Error is not null) return Failures.Validation<StudentReportView>(range.Error);

        var linked = await _db.StudentGuardians.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(g => g.GuardianUserId == userId && g.StudentId == studentId && g.Student.IsActive, ct);

        return linked
            ? await BuildViewAsync(studentId, range.From, range.To, true, null, ct)
            : Failures.NotFound<StudentReportView>("Student");
    }

    // The guardian fills only the columns the teacher opened for guardians
    public async Task<Result<StudentReportView>> GuardianSaveAsync(
        Guid studentId, GuardianSaveRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<StudentReportView>();

        var linked = await _db.StudentGuardians.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(g => g.GuardianUserId == userId && g.StudentId == studentId && g.Student.IsActive, ct);

        if (!linked) return Failures.NotFound<StudentReportView>("Student");

        var today = BdTime.Today;
        if (request.Date == default || request.Date > today || request.Date < today.AddDays(-GuardianBackDays))
            return Failures.Validation<StudentReportView>(
                $"You can fill only the last {GuardianBackDays + 1} days (including today).");

        var batch = await _db.Batches.IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.Id == request.BatchId && b.IsActive)
            .Select(b => new { b.Id, b.OrganizationId })
            .FirstOrDefaultAsync(ct);

        var enrolled = batch is not null && await _db.Enrollments.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(e => e.StudentId == studentId && e.BatchId == request.BatchId && e.IsActive, ct);

        if (batch is null || !enrolled) return Failures.NotFound<StudentReportView>("Batch");

        var columns = (await _db.ReportColumns.IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.BatchId == batch.Id && c.IsActive)
                .Select(c => new ColumnInfo(c.Id, c.Name, c.Type, c.GuardianCanEdit))
                .ToListAsync(ct))
            .ToDictionary(c => c.Id);

        var problem = CheckValues(request.Values, columns, guardian: true);
        if (problem is not null) return Failures.Validation<StudentReportView>(problem);

        var report = await _db.DailyReports.IgnoreQueryFilters()
            .Include(r => r.Values)
            .FirstOrDefaultAsync(r => r.BatchId == batch.Id && r.StudentId == studentId && r.Date == request.Date, ct);

        if (report is null)
        {
            // A row made by the guardian has no teacher fields: it still counts as "not filled" for the teacher
            var created = new DailyReport
            {
                OrganizationId = batch.OrganizationId,
                BatchId = batch.Id,
                StudentId = studentId,
                Date = request.Date
            };

            ApplyValues(created, true, request.Values, batch.OrganizationId, byGuardian: true);
            _db.DailyReports.Add(created);
        }
        else
        {
            ApplyValues(report, false, request.Values, batch.OrganizationId, byGuardian: true);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Failures.Conflict<StudentReportView>("The report was changed by another request. Please try again.");
        }

        _db.ChangeTracker.Clear();
        return await BuildViewAsync(studentId, today.AddDays(-GuardianBackDays), today, true, null, ct);
    }

    // =====================================================================
    // Builders
    // =====================================================================

    private async Task<ReportBoard> BuildBoardAsync(BatchInfo batch, DateOnly date, CancellationToken ct)
    {
        var people = await EnrolledAsync(batch.Id, ct);

        var columns = await _db.ReportColumns.AsNoTracking()
            .Where(c => c.BatchId == batch.Id && c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new ColumnDto(c.Id, c.Name, c.Type, c.GuardianCanEdit, c.IsActive, c.SortOrder))
            .ToListAsync(ct);

        var entries = (await _db.DailyReports.AsNoTracking()
                .Where(r => r.BatchId == batch.Id && r.Date == date)
                .Select(r => new
                {
                    r.StudentId,
                    r.HomeworkDone,
                    r.StudyDone,
                    r.Remark,
                    Filled = r.TeacherFilledAt != null,
                    Values = r.Values
                        .Select(v => new ValueDto(v.ColumnId, v.BoolValue, v.NumberValue, v.TextValue, v.ByGuardian))
                        .ToList()
                })
                .ToListAsync(ct))
            .ToDictionary(e => e.StudentId);

        // Attendance of that day, filled by the attendance module
        var attendance = (await _db.Attendances.AsNoTracking()
                .Where(a => a.ClassSession.BatchId == batch.Id && a.ClassSession.Date == date)
                .Select(a => new { a.StudentId, a.Status })
                .ToListAsync(ct))
            .GroupBy(a => a.StudentId)
            .ToDictionary(g => g.Key, g => g.First().Status);

        // Cycle progress from Step 15 (only students who have a plan)
        var cycles = (await _db.TuitionCycles.AsNoTracking()
                .Where(c => c.Status == CycleStatus.Active && c.Plan.IsActive && c.Plan.Enrollment.BatchId == batch.Id)
                .Select(c => new
                {
                    StudentId = c.Plan.Enrollment.StudentId,
                    c.TargetDays,
                    Counted = _db.CycleDays.Count(d => d.CycleId == c.Id && d.IsCounted)
                })
                .ToListAsync(ct))
            .GroupBy(c => c.StudentId)
            .ToDictionary(g => g.Key, g => g.First());

        var rows = new List<BoardRow>(people.Count);

        foreach (var person in people)
        {
            entries.TryGetValue(person.Id, out var entry);
            cycles.TryGetValue(person.Id, out var cycle);

            rows.Add(new BoardRow(
                person.Id,
                person.Name,
                entry?.Filled ?? false,
                entry?.HomeworkDone,
                entry?.StudyDone,
                entry?.Remark,
                entry?.Values ?? new List<ValueDto>(),
                attendance.TryGetValue(person.Id, out var status) ? status : null,
                cycle?.Counted,
                cycle?.TargetDays));
        }

        return new ReportBoard(
            batch.Id, batch.Name, date, columns, rows, rows.Count(r => r.Filled), rows.Count);
    }

    private async Task<Result<StudentReportView>> BuildViewAsync(
        Guid studentId, DateOnly from, DateOnly to, bool ignoreFilters, Guid? teacherId, CancellationToken ct)
    {
        IQueryable<T> F<T>(IQueryable<T> q) where T : class => ignoreFilters ? q.IgnoreQueryFilters() : q;

        var name = await F(_db.Students.AsNoTracking())
            .Where(s => s.Id == studentId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(ct);

        if (name is null) return Failures.NotFound<StudentReportView>("Student");

        var enrollQuery = F(_db.Enrollments.AsNoTracking()).Where(e => e.StudentId == studentId && e.IsActive);
        if (teacherId is { } t) enrollQuery = enrollQuery.Where(e => e.Batch.TeacherId == t);

        var batches = await enrollQuery
            .OrderBy(e => e.Batch.Name)
            .Select(e => new { e.BatchId, BatchName = e.Batch.Name })
            .ToListAsync(ct);

        // A teacher who does not teach this student gets "not found"
        if (batches.Count == 0 && teacherId is not null) return Failures.NotFound<StudentReportView>("Student");

        var batchIds = batches.Select(b => b.BatchId).ToList();

        var columns = await F(_db.ReportColumns.AsNoTracking())
            .Where(c => batchIds.Contains(c.BatchId) && c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.BatchId, c.Id, c.Name, c.Type, c.GuardianCanEdit, c.IsActive, c.SortOrder })
            .ToListAsync(ct);

        var entries = await F(_db.DailyReports.AsNoTracking())
            .Where(r => r.StudentId == studentId && batchIds.Contains(r.BatchId) && r.Date >= from && r.Date <= to)
            .OrderBy(r => r.Date)
            .Select(r => new
            {
                r.BatchId,
                r.Date,
                r.HomeworkDone,
                r.StudyDone,
                r.Remark,
                Filled = r.TeacherFilledAt != null,
                Values = r.Values
                    .Select(v => new ValueDto(v.ColumnId, v.BoolValue, v.NumberValue, v.TextValue, v.ByGuardian))
                    .ToList()
            })
            .ToListAsync(ct);

        var attendance = await F(_db.Attendances.AsNoTracking())
            .Where(a => a.StudentId == studentId
                        && batchIds.Contains(a.ClassSession.BatchId)
                        && a.ClassSession.Date >= from && a.ClassSession.Date <= to)
            .Select(a => new { a.ClassSession.BatchId, a.ClassSession.Date, a.Status })
            .ToListAsync(ct);

        var views = new List<BatchReportView>();

        foreach (var batch in batches)
        {
            var batchColumns = columns
                .Where(c => c.BatchId == batch.BatchId)
                .Select(c => new ColumnDto(c.Id, c.Name, c.Type, c.GuardianCanEdit, c.IsActive, c.SortOrder))
                .ToList();

            var mine = entries.Where(e => e.BatchId == batch.BatchId).ToList();
            var att = attendance.Where(a => a.BatchId == batch.BatchId).ToList();

            var attByDate = att.GroupBy(a => a.Date).ToDictionary(g => g.Key, g => g.First().Status);

            var days = mine
                .Select(e => new StudentReportDay(
                    e.Date, e.HomeworkDone, e.StudyDone, e.Remark,
                    attByDate.TryGetValue(e.Date, out var s) ? s : null,
                    e.Values, e.Filled))
                .ToList();

            var hwYes = mine.Count(e => e.HomeworkDone == true);
            var hwNo = mine.Count(e => e.HomeworkDone == false);
            var stYes = mine.Count(e => e.StudyDone == true);
            var stNo = mine.Count(e => e.StudyDone == false);

            var summary = new ReportSummary(
                mine.Count,
                hwYes, hwNo, Percent(hwYes, hwNo),
                stYes, stNo, Percent(stYes, stNo),
                att.Count(a => a.Status == AttendanceStatus.Present),
                att.Count(a => a.Status == AttendanceStatus.Absent),
                att.Count(a => a.Status == AttendanceStatus.Late));

            var series = batchColumns
                .Where(c => c.Type == ReportColumnType.Number)
                .Select(c => new NumberSeries(
                    c.Id, c.Name,
                    mine.SelectMany(e => e.Values
                            .Where(v => v.ColumnId == c.Id && v.NumberValue != null)
                            .Select(v => new SeriesPoint(e.Date, v.NumberValue!.Value)))
                        .OrderBy(p => p.Date)
                        .ToList()))
                .ToList();

            views.Add(new BatchReportView(batch.BatchId, batch.BatchName, batchColumns, days, summary, series));
        }

        return Result<StudentReportView>.Success(new StudentReportView(studentId, name, from, to, views));
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private static decimal Percent(int yes, int no)
        => yes + no == 0 ? 0m : Math.Round(yes * 100m / (yes + no), 1);

    private static ColumnDto ToColumnDto(ReportColumn c)
        => new(c.Id, c.Name, c.Type, c.GuardianCanEdit, c.IsActive, c.SortOrder);

    private static string? CheckTeacherDate(DateOnly date)
    {
        var today = BdTime.Today;

        if (date == default || date > today) return "Date cannot be in the future.";
        if (date < today.AddDays(-TeacherBackDays)) return $"Date cannot be older than {TeacherBackDays} days.";
        return null;
    }

    private static (DateOnly From, DateOnly To, string? Error) NormalizeRange(ReportRangeQuery query)
    {
        var today = BdTime.Today;
        var to = query.To ?? today;
        var from = query.From ?? to.AddDays(-29);

        if (to > today) return (from, to, "The end date cannot be in the future.");
        if (from > to) return (from, to, "The start date must be before the end date.");
        if (to.DayNumber - from.DayNumber > MaxRangeDays) return (from, to, $"The range can be at most {MaxRangeDays} days.");

        return (from, to, null);
    }

    private async Task<List<Person>> EnrolledAsync(Guid batchId, CancellationToken ct)
        => await _db.Enrollments.AsNoTracking()
            .Where(e => e.BatchId == batchId && e.IsActive && e.Student.IsActive)
            .OrderBy(e => e.Student.Name).ThenBy(e => e.StudentId)
            .Select(e => new Person(e.StudentId, e.Student.Name))
            .Take(MaxStudents)
            .ToListAsync(ct);

    private async Task<Dictionary<Guid, ColumnInfo>> ActiveColumnsAsync(Guid batchId, CancellationToken ct)
        => (await _db.ReportColumns.AsNoTracking()
                .Where(c => c.BatchId == batchId && c.IsActive)
                .Select(c => new ColumnInfo(c.Id, c.Name, c.Type, c.GuardianCanEdit))
                .ToListAsync(ct))
            .ToDictionary(c => c.Id);

    private static bool IsEmpty(ValueInput v)
        => v.BoolValue is null && v.NumberValue is null && string.IsNullOrWhiteSpace(v.TextValue);

    // Returns an error message, or null when every value fits its column
    private static string? CheckValues(
        List<ValueInput>? values, IReadOnlyDictionary<Guid, ColumnInfo> columns, bool guardian)
    {
        if (values is null) return null;

        if (values.Select(v => v.ColumnId).Distinct().Count() != values.Count)
            return "A column cannot appear twice for one student.";

        foreach (var v in values)
        {
            if (!columns.TryGetValue(v.ColumnId, out var col))
                return "A report column was not found or is not active.";

            if (guardian && !col.GuardianCanEdit)
                return $"Column '{col.Name}' cannot be edited by a guardian.";

            string? error = col.Type switch
            {
                ReportColumnType.YesNo => v.NumberValue is not null || !string.IsNullOrWhiteSpace(v.TextValue)
                    ? $"Column '{col.Name}' accepts only a yes/no value (boolValue)."
                    : null,

                ReportColumnType.Number => v.BoolValue is not null || !string.IsNullOrWhiteSpace(v.TextValue)
                    ? $"Column '{col.Name}' accepts only a number (numberValue)."
                    : v.NumberValue is { } n && (n < 0 || n > 100000 || decimal.Round(n, 2) != n)
                        ? $"Column '{col.Name}' must be between 0 and 100000 with at most 2 decimals."
                        : null,

                _ => v.BoolValue is not null || v.NumberValue is not null
                    ? $"Column '{col.Name}' accepts only text (textValue)."
                    : v.TextValue is { } t && t.Trim().Length > 500
                        ? $"Column '{col.Name}' text is too long (500 characters at most)."
                        : null
            };

            if (error is not null) return error;
        }

        return null;
    }

    // New values of an already tracked report are added through the DbSet, not through the collection:
    // an entity with a ready Guid key reached through a navigation would be treated as existing.
    private void ApplyValues(
        DailyReport report, bool isNewReport, List<ValueInput>? values, Guid organizationId, bool byGuardian)
    {
        if (values is null) return;

        foreach (var v in values)
        {
            var existing = report.Values.FirstOrDefault(x => x.ColumnId == v.ColumnId);

            if (IsEmpty(v))
            {
                if (existing is not null) _db.ReportValues.Remove(existing);
                continue;
            }

            var text = string.IsNullOrWhiteSpace(v.TextValue) ? null : v.TextValue.Trim();

            if (existing is null)
            {
                var created = new ReportValue
                {
                    OrganizationId = organizationId,
                    ColumnId = v.ColumnId,
                    BoolValue = v.BoolValue,
                    NumberValue = v.NumberValue,
                    TextValue = text,
                    ByGuardian = byGuardian
                };

                if (isNewReport)
                {
                    report.Values.Add(created);
                }
                else
                {
                    created.DailyReportId = report.Id;
                    _db.ReportValues.Add(created);
                }
            }
            else
            {
                existing.BoolValue = v.BoolValue;
                existing.NumberValue = v.NumberValue;
                existing.TextValue = text;
                existing.ByGuardian = byGuardian;
            }
        }
    }

    private static string DayKey(DayOfWeek day) => day switch
    {
        DayOfWeek.Saturday => "Sat",
        DayOfWeek.Sunday => "Sun",
        DayOfWeek.Monday => "Mon",
        DayOfWeek.Tuesday => "Tue",
        DayOfWeek.Wednesday => "Wed",
        DayOfWeek.Thursday => "Thu",
        _ => "Fri"
    };
}