using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Exams;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class ExamService : IExamService
{
    private const decimal WeakTopicThreshold = 50m;

    private sealed record ExamRow(
        Guid Id, Guid BatchId, string BatchName, string Title, DateOnly Date,
        decimal TotalMarks, List<ExamTopicDto> Topics, int ResultCount);

    private static readonly Expression<Func<Exam, ExamRow>> ToRow = e => new ExamRow(
        e.Id, e.BatchId, e.Batch.Name, e.Title, e.Date, e.TotalMarks,
        e.Topics.OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .Select(t => new ExamTopicDto(t.Id, t.Name, t.MaxMarks)).ToList(),
        e.Results.Count);

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public ExamService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    private bool IsTeacher => _currentUser.Role == nameof(UserRole.Teacher);

    // Tenant filter is automatic. Teachers see only exams of their own batches.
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

    private IQueryable<Exam> ScopedExams()
    {
        var q = _db.Exams.AsQueryable();

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(e => e.Batch.TeacherId == uid);
        }

        return q;
    }

    // ---------- Exams ----------

    public async Task<Result<PagedResult<ExamDto>>> ListByBatchAsync(
        Guid batchId, ExamListQuery query, CancellationToken ct)
    {
        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        if (!await ScopedBatches().AsNoTracking().AnyAsync(b => b.Id == batchId, ct))
            return Failures.NotFound<PagedResult<ExamDto>>("Batch");

        var q = _db.Exams.AsNoTracking().Where(e => e.BatchId == batchId);
        var total = await q.CountAsync(ct);

        var rows = await q
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(ToRow)
            .ToListAsync(ct);

        var items = rows.Select(ToDto).ToList();
        return Result<PagedResult<ExamDto>>.Success(new PagedResult<ExamDto>(items, page, pageSize, total));
    }

    public async Task<Result<ExamDto>> CreateAsync(Guid batchId, CreateExamRequest request, CancellationToken ct)
    {
        var batch = await ScopedBatches().AsNoTracking()
            .Where(b => b.Id == batchId)
            .Select(b => new { b.Id, b.IsActive })
            .FirstOrDefaultAsync(ct);

        if (batch is null) return Failures.NotFound<ExamDto>("Batch");
        if (!batch.IsActive) return Failures.Validation<ExamDto>("Batch is not active.");

        var exam = new Exam
        {
            BatchId = batchId,
            Title = request.Title.Trim(),
            Date = request.Date,
            TotalMarks = request.TotalMarks
        };

        // Increasing CreatedAt keeps topics in the order they were sent
        var start = DateTime.UtcNow;
        var index = 0;

        foreach (var topic in request.Topics ?? new List<ExamTopicRequest>())
        {
            exam.Topics.Add(new ExamTopic
            {
                Name = topic.Name.Trim(),
                MaxMarks = topic.MaxMarks,
                CreatedAt = start.AddTicks(index++ * 10),
                UpdatedAt = start
            });
        }

        // OrganizationId of the exam and its topics is stamped automatically in SaveChangesAsync
        _db.Exams.Add(exam);
        await _db.SaveChangesAsync(ct);

        var row = await _db.Exams.AsNoTracking().Where(e => e.Id == exam.Id).Select(ToRow).FirstAsync(ct);
        return Result<ExamDto>.Success(ToDto(row));
    }

    // ---------- Results ----------

    public async Task<Result<MeritList>> GetResultsAsync(Guid examId, CancellationToken ct)
    {
        var list = await BuildMeritListAsync(examId, ct);
        return list is null ? Failures.NotFound<MeritList>("Exam") : Result<MeritList>.Success(list);
    }

    public async Task<Result<MeritList>> EnterResultsAsync(Guid examId, EnterResultsRequest request, CancellationToken ct)
    {
        var exam = await ScopedExams().AsNoTracking()
            .Where(e => e.Id == examId)
            .Select(e => new
            {
                e.Id,
                e.BatchId,
                e.TotalMarks,
                Topics = e.Topics.Select(t => new { t.Id, t.MaxMarks }).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (exam is null) return Failures.NotFound<MeritList>("Exam");

        // Only students who are actively enrolled in this batch can get marks
        var enrolled = (await _db.Enrollments.AsNoTracking()
                .Where(e => e.BatchId == exam.BatchId && e.IsActive)
                .Select(e => e.StudentId)
                .ToListAsync(ct))
            .ToHashSet();

        if (request.Results.Any(r => !enrolled.Contains(r.StudentId)))
            return Failures.Validation<MeritList>("Some students are not actively enrolled in this batch.");

        var topicMax = exam.Topics.ToDictionary(t => t.Id, t => t.MaxMarks);
        var totals = new Dictionary<Guid, decimal>();

        foreach (var entry in request.Results)
        {
            decimal total;

            if (topicMax.Count > 0)
            {
                var marks = entry.TopicMarks;
                if (marks is null || marks.Count != topicMax.Count)
                    return Failures.Validation<MeritList>("Every student needs marks for all topics.");

                if (marks.Select(m => m.TopicId).Distinct().Count() != marks.Count
                    || marks.Any(m => !topicMax.ContainsKey(m.TopicId)))
                    return Failures.Validation<MeritList>("Topic marks contain an invalid or repeated topic.");

                if (marks.Any(m => m.Marks < 0 || m.Marks > topicMax[m.TopicId] || decimal.Round(m.Marks, 2) != m.Marks))
                    return Failures.Validation<MeritList>("Each topic mark must be between 0 and its maximum.");

                total = marks.Sum(m => m.Marks);
            }
            else
            {
                if (entry.Marks is not { } value || value < 0 || value > exam.TotalMarks
                    || decimal.Round(value, 2) != value)
                    return Failures.Validation<MeritList>($"Marks must be between 0 and {exam.TotalMarks:0.##}.");

                total = value;
            }

            totals[entry.StudentId] = total;
        }

        var ids = totals.Keys.ToList();

        // One query loads all existing results, no query per student
        var existing = await _db.ExamResults
            .Include(r => r.TopicMarks)
            .Where(r => r.ExamId == examId && ids.Contains(r.StudentId))
            .ToDictionaryAsync(r => r.StudentId, ct);

        foreach (var entry in request.Results)
        {
            var total = totals[entry.StudentId];

            if (existing.TryGetValue(entry.StudentId, out var result))
            {
                result.Marks = total;

                // Existing topic rows are updated in place (no delete and insert)
                foreach (var m in entry.TopicMarks ?? new List<TopicMarkEntry>())
                {
                    var row = result.TopicMarks.FirstOrDefault(x => x.ExamTopicId == m.TopicId);
                    if (row is not null) row.Marks = m.Marks;
                    else result.TopicMarks.Add(new ExamTopicMark { ExamTopicId = m.TopicId, Marks = m.Marks });
                }
            }
            else
            {
                var created = new ExamResult { ExamId = examId, StudentId = entry.StudentId, Marks = total };

                foreach (var m in entry.TopicMarks ?? new List<TopicMarkEntry>())
                    created.TopicMarks.Add(new ExamTopicMark { ExamTopicId = m.TopicId, Marks = m.Marks });

                _db.ExamResults.Add(created);
            }
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A parallel request saved the same (exam, student) result
            return Failures.Conflict<MeritList>("Results were changed by another request. Please try again.");
        }

        var list = await BuildMeritListAsync(examId, ct);
        return list is null ? Failures.NotFound<MeritList>("Exam") : Result<MeritList>.Success(list);
    }

    private async Task<MeritList?> BuildMeritListAsync(Guid examId, CancellationToken ct)
    {
        var exam = await ScopedExams().AsNoTracking()
            .Where(e => e.Id == examId)
            .Select(e => new
            {
                e.Id,
                e.Title,
                e.Date,
                e.TotalMarks,
                BatchName = e.Batch.Name,
                Topics = e.Topics.OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
                    .Select(t => new ExamTopicDto(t.Id, t.Name, t.MaxMarks)).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (exam is null) return null;

        var results = await _db.ExamResults.AsNoTracking()
            .Where(r => r.ExamId == examId)
            .OrderByDescending(r => r.Marks).ThenBy(r => r.Student.Name).ThenBy(r => r.Id)
            .Select(r => new
            {
                r.StudentId,
                StudentName = r.Student.Name,
                r.Marks,
                TopicMarks = r.TopicMarks.Select(m => new TopicMarkDto(m.ExamTopicId, m.Marks)).ToList()
            })
            .ToListAsync(ct);

        // Equal marks share one rank (1, 2, 2, 4)
        var rows = new List<MeritRow>(results.Count);
        var rank = 0;
        var position = 0;
        decimal? previous = null;

        foreach (var r in results)
        {
            position++;
            if (previous != r.Marks) rank = position;
            previous = r.Marks;

            var percent = exam.TotalMarks > 0 ? Math.Round(r.Marks / exam.TotalMarks * 100m, 1) : 0m;
            rows.Add(new MeritRow(rank, r.StudentId, r.StudentName, r.Marks, percent, r.TopicMarks));
        }

        return new MeritList(exam.Id, exam.Title, exam.Date, exam.BatchName, exam.TotalMarks, exam.Topics, rows);
    }

    // ---------- Student progress ----------

    // Owner, Staff and Teacher. A teacher sees only students and marks of their own batches.
    public async Task<Result<StudentExamProgress>> GetStudentProgressAsync(Guid studentId, CancellationToken ct)
    {
        Guid? teacherId = null;

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return Failures.Forbidden<StudentExamProgress>();
            teacherId = uid;

            if (!await _db.Enrollments.AsNoTracking()
                    .AnyAsync(e => e.StudentId == studentId && e.Batch.TeacherId == uid, ct))
                return Failures.NotFound<StudentExamProgress>("Student");
        }

        return await BuildProgressAsync(studentId, teacherId, ct);
    }

    // Student portal: the student record must be connected to this account (Student.UserId).
    // There is no workspace in this token, so the tenant filter is bypassed ON PURPOSE.
    public async Task<Result<StudentExamProgress>> GetMyProgressAsync(Guid studentId, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<StudentExamProgress>();

        var owned = await _db.Students.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(s => s.Id == studentId && s.UserId == userId && s.IsActive, ct);

        return owned
            ? await BuildProgressAsync(studentId, null, ct, ignoreFilters: true)
            : Failures.NotFound<StudentExamProgress>("Student");
    }

    public async Task<Result<StudentExamProgress>> GetChildProgressAsync(Guid studentId, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<StudentExamProgress>();

        // Not a linked child: answer "not found", never reveal that the student exists
        var linked = await _db.StudentGuardians.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(g => g.GuardianUserId == userId && g.StudentId == studentId && g.Student.IsActive, ct);

        return linked
            ? await BuildProgressAsync(studentId, null, ct, ignoreFilters: true)
            : Failures.NotFound<StudentExamProgress>("Student");
    }

    private static IQueryable<T> Scope<T>(IQueryable<T> query, bool ignoreFilters) where T : class
        => ignoreFilters ? query.IgnoreQueryFilters() : query;

    private async Task<Result<StudentExamProgress>> BuildProgressAsync(
        Guid studentId, Guid? teacherId, CancellationToken ct, bool ignoreFilters = false)
    {
        var name = await Scope(_db.Students.AsNoTracking(), ignoreFilters)
            .Where(s => s.Id == studentId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(ct);

        if (name is null) return Failures.NotFound<StudentExamProgress>("Student");

        var scoreQuery = Scope(_db.ExamResults.AsNoTracking(), ignoreFilters).Where(r => r.StudentId == studentId);
        if (teacherId is { } t1) scoreQuery = scoreQuery.Where(r => r.Exam.Batch.TeacherId == t1);

        // Last 12 exams, with the student's rank among everyone who took that exam
        var scoreRows = await scoreQuery
            .OrderByDescending(r => r.Exam.Date).ThenByDescending(r => r.CreatedAt)
            .Take(12)
            .Select(r => new
            {
                r.ExamId,
                r.Exam.Title,
                r.Exam.Date,
                BatchName = r.Exam.Batch.Name,
                r.Marks,
                r.Exam.TotalMarks,
                Higher = _db.ExamResults.Count(x => x.ExamId == r.ExamId && x.Marks > r.Marks),
                Participants = _db.ExamResults.Count(x => x.ExamId == r.ExamId)
            })
            .ToListAsync(ct);

        // Oldest first, so the list can be drawn directly as a progress graph
        var scores = scoreRows
            .OrderBy(s => s.Date)
            .Select(s => new ExamScore(
                s.ExamId, s.Title, s.Date, s.BatchName, s.Marks, s.TotalMarks,
                s.TotalMarks > 0 ? Math.Round(s.Marks / s.TotalMarks * 100m, 1) : 0m,
                s.Higher + 1, s.Participants))
            .ToList();

        var average = scores.Count == 0 ? 0m : Math.Round(scores.Average(s => s.Percent), 1);

        // Weak topics: topic-wise marks added up over all exams, grouped in the database
        var topicQuery = Scope(_db.ExamTopicMarks.AsNoTracking(), ignoreFilters)
            .Where(m => m.ExamResult.StudentId == studentId);
        if (teacherId is { } t2) topicQuery = topicQuery.Where(m => m.ExamResult.Exam.Batch.TeacherId == t2);

        var topicRows = await topicQuery
            .GroupBy(m => new { BatchName = m.ExamResult.Exam.Batch.Name, Topic = m.ExamTopic.Name })
            .Select(g => new
            {
                g.Key.BatchName,
                g.Key.Topic,
                Obtained = g.Sum(x => x.Marks),
                Max = g.Sum(x => x.ExamTopic.MaxMarks)
            })
            .ToListAsync(ct);

        var weak = topicRows
            .Where(x => x.Max > 0)
            .Select(x => new WeakTopic(x.BatchName, x.Topic, x.Obtained, x.Max, Math.Round(x.Obtained / x.Max * 100m, 1)))
            .Where(x => x.Percent < WeakTopicThreshold)
            .OrderBy(x => x.Percent)
            .Take(10)
            .ToList();

        return Result<StudentExamProgress>.Success(new StudentExamProgress(studentId, name, average, scores, weak));
    }

    private static ExamDto ToDto(ExamRow r)
        => new(r.Id, r.BatchId, r.BatchName, r.Title, r.Date, r.TotalMarks, r.Topics, r.ResultCount);
}