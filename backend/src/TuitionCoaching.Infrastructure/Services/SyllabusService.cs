using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Syllabus;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class SyllabusService : ISyllabusService
{
    private const int MaxTopicsPerBatch = 500;

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public SyllabusService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    private bool IsTeacher => _currentUser.Role == nameof(UserRole.Teacher);

    // Tenant filter is automatic. Teachers see only their own batches.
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

    private IQueryable<SyllabusTopic> ScopedTopics()
    {
        var q = _db.SyllabusTopics.AsQueryable();

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(t => t.Batch.TeacherId == uid);
        }

        return q;
    }

    public async Task<Result<SyllabusProgress>> GetAsync(Guid batchId, CancellationToken ct)
    {
        var batch = await ScopedBatches().AsNoTracking()
            .Where(b => b.Id == batchId)
            .Select(b => new { b.Id, b.Name })
            .FirstOrDefaultAsync(ct);

        if (batch is null) return Failures.NotFound<SyllabusProgress>("Batch");

        var topics = await _db.SyllabusTopics.AsNoTracking()
            .Where(t => t.BatchId == batchId)
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .Select(t => new { t.Id, t.Chapter, t.Title, t.IsDone, t.DoneDate })
            .ToListAsync(ct);

        // GroupBy keeps the order of first appearance, so chapters stay in the order they were added
        var chapters = topics
            .GroupBy(t => t.Chapter)
            .Select(g => new ChapterProgress(
                g.Key,
                g.Count(),
                g.Count(x => x.IsDone),
                g.Select(x => new SyllabusTopicDto(x.Id, x.Title, x.IsDone, x.DoneDate)).ToList()))
            .ToList();

        var total = topics.Count;
        var done = topics.Count(t => t.IsDone);
        var percent = total == 0 ? 0m : Math.Round(done * 100m / total, 1);

        return Result<SyllabusProgress>.Success(
            new SyllabusProgress(batch.Id, batch.Name, total, done, percent, chapters));
    }

    public async Task<Result<SyllabusProgress>> AddAsync(Guid batchId, AddSyllabusRequest request, CancellationToken ct)
    {
        if (!await ScopedBatches().AnyAsync(b => b.Id == batchId, ct))
            return Failures.NotFound<SyllabusProgress>("Batch");

        var existing = await _db.SyllabusTopics.CountAsync(t => t.BatchId == batchId, ct);
        if (existing + request.Topics.Count > MaxTopicsPerBatch)
            return Failures.Validation<SyllabusProgress>($"A batch can have at most {MaxTopicsPerBatch} topics.");

        // Increasing CreatedAt keeps the order exactly as the user sent it
        var start = DateTime.UtcNow;
        var index = 0;

        foreach (var input in request.Topics)
        {
            _db.SyllabusTopics.Add(new SyllabusTopic
            {
                BatchId = batchId,
                Chapter = input.Chapter.Trim(),
                Title = input.Title.Trim(),
                CreatedAt = start.AddTicks(index++ * 10),
                UpdatedAt = start
            });
        }

        await _db.SaveChangesAsync(ct);
        return await GetAsync(batchId, ct);
    }

    public async Task<Result<SyllabusProgress>> UpdateAsync(
        Guid topicId, UpdateSyllabusTopicRequest request, CancellationToken ct)
    {
        var topic = await ScopedTopics().FirstOrDefaultAsync(t => t.Id == topicId, ct);
        if (topic is null) return Failures.NotFound<SyllabusProgress>("Topic");

        topic.Chapter = request.Chapter.Trim();
        topic.Title = request.Title.Trim();

        await _db.SaveChangesAsync(ct);
        return await GetAsync(topic.BatchId, ct);
    }

    public async Task<Result<SyllabusProgress>> SetDoneAsync(Guid topicId, SetDoneRequest request, CancellationToken ct)
    {
        var topic = await ScopedTopics().FirstOrDefaultAsync(t => t.Id == topicId, ct);
        if (topic is null) return Failures.NotFound<SyllabusProgress>("Topic");

        var today = BdTime.Today;
        if (request.IsDone && request.DoneDate > today)
            return Failures.Validation<SyllabusProgress>("Done date cannot be in the future.");

        topic.IsDone = request.IsDone;
        topic.DoneDate = request.IsDone ? (request.DoneDate ?? today) : null;

        await _db.SaveChangesAsync(ct);
        return await GetAsync(topic.BatchId, ct);
    }

    // Nothing else points to a syllabus topic, so it can be deleted safely
    public async Task<Result<SyllabusProgress>> DeleteAsync(Guid topicId, CancellationToken ct)
    {
        var topic = await ScopedTopics().FirstOrDefaultAsync(t => t.Id == topicId, ct);
        if (topic is null) return Failures.NotFound<SyllabusProgress>("Topic");

        var batchId = topic.BatchId;
        _db.SyllabusTopics.Remove(topic);
        await _db.SaveChangesAsync(ct);

        return await GetAsync(batchId, ct);
    }
}