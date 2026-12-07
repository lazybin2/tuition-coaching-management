using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Cycles;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class CycleService : ICycleService
{
    private sealed record CycleStats(int Counted, int TeacherOff, int Makeups);

    private sealed record ApplyOutcome(Guid CycleId, bool CycleCompleted);

    private sealed record PlanRow(
        Guid Id, Guid EnrollmentId, Guid StudentId, string StudentName, Guid BatchId, string BatchName,
        CycleType Type, int? DaysPerCycle, string? WeekDays, DateOnly? StartDate,
        bool CountStudentAbsent, decimal CycleFee, bool IsActive);

    private static readonly Expression<Func<StudentPlan, PlanRow>> ToRow = p => new PlanRow(
        p.Id, p.EnrollmentId, p.Enrollment.StudentId, p.Enrollment.Student.Name,
        p.Enrollment.BatchId, p.Enrollment.Batch.Name,
        p.Type, p.DaysPerCycle, p.WeekDays, p.StartDate, p.CountStudentAbsent, p.CycleFee, p.IsActive);

    private readonly AppDbContext _db;

    public CycleService(AppDbContext db) => _db = db;

    // =====================================================================
    // Reading
    // =====================================================================

    public async Task<Result<PagedResult<PlanDto>>> ListAsync(PlanListQuery query, CancellationToken ct)
    {
        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);
        var today = BdTime.Today;

        // Monthly cycles whose end date has passed are closed and the next ones are opened first
        var overdue = await _db.TuitionCycles.AsNoTracking()
            .Where(c => c.Status == CycleStatus.Active && c.EndDate < today
                        && c.Plan.Type == CycleType.Monthly && c.Plan.IsActive)
            .Select(c => c.PlanId)
            .Distinct()
            .Take(200)
            .ToListAsync(ct);

        foreach (var planId in overdue) await EnsureCurrentAsync(planId, ct);

        var q = _db.StudentPlans.AsNoTracking().AsQueryable();
        if (query.BatchId is { } batchId) q = q.Where(p => p.Enrollment.BatchId == batchId);
        if (query.Type is { } type) q = q.Where(p => p.Type == type);
        if (query.IsActive is { } active) q = q.Where(p => p.IsActive == active);

        var total = await q.CountAsync(ct);

        var rows = await q
            .OrderBy(p => p.Enrollment.Student.Name).ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(ToRow)
            .ToListAsync(ct);

        var ids = rows.Select(r => r.Id).ToList();

        var hasCycle = (await _db.TuitionCycles.AsNoTracking()
                .Where(c => ids.Contains(c.PlanId))
                .Select(c => c.PlanId)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet();

        var current = (await _db.TuitionCycles.AsNoTracking()
                .Where(c => ids.Contains(c.PlanId) && c.Status == CycleStatus.Active)
                .ToListAsync(ct))
            .GroupBy(c => c.PlanId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Number).First());

        var stats = await StatsAsync(current.Values.Select(c => c.Id).ToList(), ct);

        var items = rows
            .Select(r =>
            {
                current.TryGetValue(r.Id, out var cycle);
                var s = cycle is not null && stats.TryGetValue(cycle.Id, out var found) ? found : null;
                return ToDto(r, cycle, s, hasCycle.Contains(r.Id));
            })
            .ToList();

        return Result<PagedResult<PlanDto>>.Success(new PagedResult<PlanDto>(items, page, pageSize, total));
    }

    public async Task<Result<PlanDetail>> GetByEnrollmentAsync(Guid enrollmentId, CancellationToken ct)
    {
        var planId = await _db.StudentPlans.AsNoTracking()
            .Where(p => p.EnrollmentId == enrollmentId)
            .Select(p => (Guid?)p.Id)
            .FirstOrDefaultAsync(ct);

        return planId is null
            ? Failures.NotFound<PlanDetail>("Plan")
            : await GetAsync(planId.Value, null, ct);
    }

    public async Task<Result<PlanDetail>> GetAsync(Guid planId, Guid? cycleId, CancellationToken ct)
    {
        if (!await _db.StudentPlans.AsNoTracking().AnyAsync(p => p.Id == planId, ct))
            return Failures.NotFound<PlanDetail>("Plan");

        await EnsureCurrentAsync(planId, ct);
        return await BuildDetailAsync(planId, cycleId, ct);
    }

    // =====================================================================
    // Plans
    // =====================================================================

    public async Task<Result<PlanDetail>> CreateAsync(Guid enrollmentId, UpsertPlanRequest request, CancellationToken ct)
    {
        var enrollment = await _db.Enrollments.AsNoTracking()
            .Where(e => e.Id == enrollmentId)
            .Select(e => new { e.Id, e.IsActive, StudentActive = e.Student.IsActive, BatchActive = e.Batch.IsActive })
            .FirstOrDefaultAsync(ct);

        if (enrollment is null) return Failures.NotFound<PlanDetail>("Enrollment");
        if (!enrollment.IsActive || !enrollment.StudentActive || !enrollment.BatchActive)
            return Failures.Validation<PlanDetail>("The student, batch and enrollment must all be active.");

        if (await _db.StudentPlans.AnyAsync(p => p.EnrollmentId == enrollmentId, ct))
            return Failures.Conflict<PlanDetail>("This student already has a plan. Update it instead.");

        var plan = new StudentPlan
        {
            EnrollmentId = enrollmentId,
            Type = request.Type,
            CountStudentAbsent = request.CountStudentAbsent,
            CycleFee = request.CycleFee
        };

        Apply(plan, request);
        _db.StudentPlans.Add(plan);

        if (plan.Type == CycleType.Monthly)
        {
            var start = plan.StartDate!.Value;
            _db.TuitionCycles.Add(new TuitionCycle
            {
                PlanId = plan.Id,
                Number = 1,
                StartDate = start,
                EndDate = CycleRules.MonthlyEnd(start)
            });
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            return Failures.Conflict<PlanDetail>("This student already has a plan.");
        }

        // A start date in the past may already need later cycles,Old cycles are not billed (backfill).
        if (plan.Type == CycleType.Monthly) await EnsureCurrentAsync(plan.Id, ct, backfill: true);

        return await BuildDetailAsync(plan.Id, null, ct);
    }

    public async Task<Result<PlanDetail>> UpdateAsync(Guid planId, UpsertPlanRequest request, CancellationToken ct)
    {
        var plan = await _db.StudentPlans.FirstOrDefaultAsync(p => p.Id == planId, ct);
        if (plan is null) return Failures.NotFound<PlanDetail>("Plan");

        if (request.Type != plan.Type)
            return Failures.Validation<PlanDetail>("The plan type cannot be changed.");

        if (plan.Type == CycleType.Monthly && request.StartDate != plan.StartDate)
            return Failures.Validation<PlanDetail>($"The start date cannot be changed (it is {plan.StartDate:yyyy-MM-dd}).");

        // Days per cycle and week days apply from the NEXT cycle. The running cycle keeps its target.
        plan.CountStudentAbsent = request.CountStudentAbsent;
        plan.CycleFee = request.CycleFee;
        Apply(plan, request);

        await _db.SaveChangesAsync(ct);
        return await BuildDetailAsync(plan.Id, null, ct);
    }

    public async Task<Result<PlanDetail>> SetActiveAsync(Guid planId, bool isActive, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await LockAsync(planId, ct);

        var plan = await _db.StudentPlans.FirstOrDefaultAsync(p => p.Id == planId, ct);
        if (plan is null) return Failures.NotFound<PlanDetail>("Plan");

        if (plan.IsActive != isActive)
        {
            plan.IsActive = isActive;

            // After a pause, a stale Monthly cycle is closed and a fresh one starts today.
            // This avoids creating many empty cycles for the paused months.
            if (isActive && plan.Type == CycleType.Monthly)
            {
                var today = BdTime.Today;
                var cycle = await _db.TuitionCycles
                    .Where(c => c.PlanId == plan.Id && c.Status == CycleStatus.Active)
                    .OrderByDescending(c => c.Number)
                    .FirstOrDefaultAsync(ct);

                if (cycle?.EndDate is { } end && end < today)
                {
                    cycle.Status = CycleStatus.Completed;
                    cycle.CompletedAt = DateTime.UtcNow;
                    cycle.SettledAt = DateTime.UtcNow;

                    _db.TuitionCycles.Add(new TuitionCycle
                    {
                        PlanId = plan.Id,
                        Number = cycle.Number + 1,
                        StartDate = today,
                        EndDate = CycleRules.MonthlyEnd(today)
                    });
                }
            }

            await _db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return await BuildDetailAsync(planId, null, ct);
    }

    // =====================================================================
    // Days
    // =====================================================================

    public async Task<Result<PlanDetail>> RecordDayAsync(Guid planId, RecordDayRequest request, CancellationToken ct)
    {
        var done = await RecordOneAsync(planId, request.Date, request.Kind, request.Note, request.MakeupForDayId, ct);
        if (!done.Succeeded) return Result<PlanDetail>.Failure(done.ErrorCode!, done.ErrorMessage!);

        return await BuildDetailAsync(planId, done.Value!.CycleId, ct);
    }

    public async Task<Result<PlanDetail>> DeleteDayAsync(Guid dayId, CancellationToken ct)
    {
        var planId = await _db.CycleDays.AsNoTracking()
            .Where(d => d.Id == dayId)
            .Select(d => (Guid?)d.PlanId)
            .FirstOrDefaultAsync(ct);

        if (planId is null) return Failures.NotFound<PlanDetail>("Day");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await LockAsync(planId.Value, ct);

        var day = await _db.CycleDays.FirstOrDefaultAsync(d => d.Id == dayId, ct);
        if (day is null) return Failures.NotFound<PlanDetail>("Day");

        var cycle = await _db.TuitionCycles.FirstAsync(c => c.Id == day.CycleId, ct);
        var plan = await _db.StudentPlans.FirstAsync(p => p.Id == day.PlanId, ct);

        var wasCompleted = cycle.Status == CycleStatus.Completed;
        // The fee of this cycle was already created, so its days are locked
        if (wasCompleted && cycle.SettledAt is not null)
            return Failures.Validation<PlanDetail>("A fee was already created for this cycle, so its days cannot be removed.");

        if (wasCompleted)
        {
            // Only the newest Day Count cycle can be reopened. Finished Monthly cycles are history.
            var latest = await _db.TuitionCycles.Where(c => c.PlanId == plan.Id).MaxAsync(c => c.Number, ct);
            if (plan.Type != CycleType.DayCount || cycle.Number != latest)
                return Failures.Validation<PlanDetail>("Days of a finished cycle cannot be removed.");
        }

        if (day.Kind == DayKind.TeacherOff && await _db.CycleDays.AnyAsync(d => d.MakeupForDayId == day.Id, ct))
            return Failures.Conflict<PlanDetail>("Remove the makeup day of this date first.");

        _db.CycleDays.Remove(day);
        await _db.SaveChangesAsync(ct);

        if (wasCompleted)
        {
            var counted = await _db.CycleDays.CountAsync(d => d.CycleId == cycle.Id && d.IsCounted, ct);

            if (counted < (cycle.TargetDays ?? int.MaxValue))
            {
                // The cycle is open again
                cycle.Status = CycleStatus.Active;
                cycle.CompletedAt = null;
                cycle.EndDate = null;
            }
            else
            {
                cycle.EndDate = await _db.CycleDays
                    .Where(d => d.CycleId == cycle.Id && d.IsCounted)
                    .MaxAsync(d => (DateOnly?)d.Date, ct);
            }

            await _db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return await BuildDetailAsync(plan.Id, cycle.Id, ct);
    }

    public async Task<Result<BulkDayResult>> RecordBulkAsync(Guid batchId, BulkDayRequest request, CancellationToken ct)
    {
        if (request.Date > BdTime.Today)
            return Failures.Validation<BulkDayResult>("Date cannot be in the future.");

        if (!await _db.Batches.AsNoTracking().AnyAsync(b => b.Id == batchId, ct))
            return Failures.NotFound<BulkDayResult>("Batch");

        var plans = await _db.StudentPlans.AsNoTracking()
            .Where(p => p.IsActive && p.Enrollment.BatchId == batchId
                        && p.Enrollment.IsActive && p.Enrollment.Student.IsActive)
            .OrderBy(p => p.Enrollment.Student.Name)
            .Select(p => new { p.Id, Name = p.Enrollment.Student.Name })
            .Take(200)
            .ToListAsync(ct);

        var exceptions = (request.Exceptions ?? new List<BulkException>()).ToDictionary(e => e.PlanId, e => e.Kind);
        var skipped = new List<BulkSkip>();
        var recorded = 0;
        var completed = 0;

        foreach (var missing in exceptions.Keys.Where(id => plans.All(p => p.Id != id)))
            skipped.Add(new BulkSkip(missing, string.Empty, "This plan is not an active plan of this batch."));

        foreach (var plan in plans)
        {
            var kind = exceptions.TryGetValue(plan.Id, out var k) ? k : DayKind.Taught;
            var result = await RecordOneAsync(plan.Id, request.Date, kind, null, null, ct);

            if (result.Succeeded)
            {
                recorded++;
                if (result.Value!.CycleCompleted) completed++;
            }
            else
            {
                skipped.Add(new BulkSkip(plan.Id, plan.Name, result.ErrorMessage ?? "Failed."));
            }

            // Keeps memory flat and avoids stale tracked rows between students
            _db.ChangeTracker.Clear();
        }

        return Result<BulkDayResult>.Success(new BulkDayResult(request.Date, recorded, completed, skipped));
    }

    // =====================================================================
    // Core: one day for one plan, inside a transaction guarded by a per-plan lock
    // =====================================================================

    private async Task<Result<ApplyOutcome>> RecordOneAsync(
        Guid planId, DateOnly date, DayKind kind, string? note, Guid? makeupFor, CancellationToken ct)
    {
        var today = BdTime.Today;
        if (date == default || date > today)
            return Failures.Validation<ApplyOutcome>("Date cannot be in the future.");
        if (!Enum.IsDefined(kind))
            return Failures.Validation<ApplyOutcome>("Day kind is not valid.");

        var cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (cleanNote is { Length: > 300 })
            return Failures.Validation<ApplyOutcome>("Note is too long.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await LockAsync(planId, ct);

        var plan = await _db.StudentPlans.FirstOrDefaultAsync(p => p.Id == planId, ct);
        if (plan is null) return Failures.NotFound<ApplyOutcome>("Plan");
        if (!plan.IsActive) return Failures.Validation<ApplyOutcome>("This plan is not active.");

        var enrolled = await _db.Enrollments.AnyAsync(
            e => e.Id == plan.EnrollmentId && e.IsActive && e.Student.IsActive, ct);
        if (!enrolled) return Failures.Validation<ApplyOutcome>("The student is not actively enrolled.");

        await RollForwardAsync(plan, today, ct);

        var counted = CycleRules.IsCounted(kind, plan.CountStudentAbsent);

        // ---- Makeup rules ----
        if (kind == DayKind.Makeup)
        {
            if (plan.Type != CycleType.Monthly)
                return Failures.Validation<ApplyOutcome>("Makeup days are only for Monthly plans.");
            if (makeupFor is null)
                return Failures.Validation<ApplyOutcome>("Choose the missed (TeacherOff) day this class replaces.");

            var off = await _db.CycleDays.AsNoTracking()
                .Where(d => d.Id == makeupFor && d.PlanId == plan.Id && d.Kind == DayKind.TeacherOff)
                .Select(d => new { d.Date })
                .FirstOrDefaultAsync(ct);

            if (off is null)
                return Failures.Validation<ApplyOutcome>("The makeup must point to a TeacherOff day of this student.");
            if (date <= off.Date)
                return Failures.Validation<ApplyOutcome>("A makeup class must be after the missed day.");
            if (await _db.CycleDays.AnyAsync(d => d.MakeupForDayId == makeupFor, ct))
                return Failures.Conflict<ApplyOutcome>("That missed day already has a makeup class.");
        }
        else if (makeupFor is not null)
        {
            return Failures.Validation<ApplyOutcome>("MakeupForDayId is only used for Makeup days.");
        }

        // ---- Find or start the cycle ----
        var cycle = await _db.TuitionCycles
            .Where(c => c.PlanId == plan.Id && c.Status == CycleStatus.Active)
            .OrderByDescending(c => c.Number)
            .FirstOrDefaultAsync(ct);

        if (plan.Type == CycleType.DayCount)
        {
            if (cycle is null)
            {
                // A new Day Count cycle starts on the next counted day
                if (!counted)
                    return Failures.Validation<ApplyOutcome>(
                        "No cycle is running. Record a counted day (Taught) to start the next cycle.");

                var last = await _db.TuitionCycles
                    .Where(c => c.PlanId == plan.Id)
                    .OrderByDescending(c => c.Number)
                    .Select(c => new { c.Number, c.EndDate })
                    .FirstOrDefaultAsync(ct);

                if (last?.EndDate is { } lastEnd && date <= lastEnd)
                    return Failures.Validation<ApplyOutcome>(
                        $"That date is on or before the end of the previous cycle ({lastEnd:yyyy-MM-dd}).");

                cycle = new TuitionCycle
                {
                    PlanId = plan.Id,
                    Number = (last?.Number ?? 0) + 1,
                    StartDate = date,
                    TargetDays = plan.DaysPerCycle,
                    Status = CycleStatus.Active
                };
                _db.TuitionCycles.Add(cycle);
            }
            else if (date < cycle.StartDate)
            {
                return Failures.Validation<ApplyOutcome>(
                    $"The date is before the running cycle started ({cycle.StartDate:yyyy-MM-dd}).");
            }
        }
        else
        {
            if (cycle is null || cycle.EndDate is not { } end || date < cycle.StartDate || date > end)
                return Failures.Validation<ApplyOutcome>(
                    cycle is null
                        ? "No cycle is running."
                        : $"The date must be inside the running cycle ({cycle.StartDate:yyyy-MM-dd} to {cycle.EndDate:yyyy-MM-dd}).");
        }

        if (await _db.CycleDays.AnyAsync(d => d.PlanId == plan.Id && d.Date == date, ct))
            return Failures.Conflict<ApplyOutcome>("This date is already recorded for this student.");

        _db.CycleDays.Add(new CycleDay
        {
            CycleId = cycle.Id,
            PlanId = plan.Id,
            Date = date,
            Kind = kind,
            IsCounted = counted,
            Note = cleanNote,
            MakeupForDayId = makeupFor
        });

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            return Failures.Conflict<ApplyOutcome>("This date was recorded by another request. Please reload.");
        }

        // ---- Day Count: finish the cycle when the target is reached ----
        var completed = false;

        if (plan.Type == CycleType.DayCount && counted && cycle.TargetDays is { } target)
        {
            var countedNow = await _db.CycleDays.CountAsync(d => d.CycleId == cycle.Id && d.IsCounted, ct);

            if (countedNow >= target)
            {
                cycle.EndDate = await _db.CycleDays
                    .Where(d => d.CycleId == cycle.Id && d.IsCounted)
                    .MaxAsync(d => (DateOnly?)d.Date, ct);
                cycle.Status = CycleStatus.Completed;
                cycle.CompletedAt = DateTime.UtcNow;

                await _db.SaveChangesAsync(ct);
                completed = true;
            }
        }

        await tx.CommitAsync(ct);
        return Result<ApplyOutcome>.Success(new ApplyOutcome(cycle.Id, completed));
    }

    // =====================================================================
    // Monthly roll-forward
    // =====================================================================

    // Opens its own transaction and lock. Safe to call from many requests at once.
    private async Task EnsureCurrentAsync(Guid planId, CancellationToken ct, bool backfill = false)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await LockAsync(planId, ct);

        var plan = await _db.StudentPlans.FirstOrDefaultAsync(p => p.Id == planId, ct);
        if (plan is not null) await RollForwardAsync(plan, BdTime.Today, ct, markSettled: backfill);

        await tx.CommitAsync(ct);
    }

    // Closes every Monthly cycle whose end date has passed and opens the next one.
    // The caller must already hold the plan lock.
    private async Task RollForwardAsync(StudentPlan plan, DateOnly today, CancellationToken ct, bool markSettled = false)
    {
        if (plan.Type != CycleType.Monthly || !plan.IsActive) return;

        var cycle = await _db.TuitionCycles
            .Where(c => c.PlanId == plan.Id && c.Status == CycleStatus.Active)
            .OrderByDescending(c => c.Number)
            .FirstOrDefaultAsync(ct);

        if (cycle is null) return;

        var changed = false;
        var guard = 0;

        while (cycle.EndDate is { } end && end < today && guard++ < 40)
        {
            var start = end.AddDays(1);
            var next = new TuitionCycle
            {
                PlanId = plan.Id,
                Number = cycle.Number + 1,
                StartDate = start,
                EndDate = CycleRules.MonthlyEnd(start),
                Status = CycleStatus.Active
            };

            cycle.Status = CycleStatus.Completed;
            cycle.CompletedAt = DateTime.UtcNow;
            if (markSettled) cycle.SettledAt = DateTime.UtcNow;
            _db.TuitionCycles.Add(next);

            cycle = next;
            changed = true;
        }

        if (changed) await _db.SaveChangesAsync(ct);
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    // Serializes work on one plan (released automatically at commit or rollback)
    private Task LockAsync(Guid planId, CancellationToken ct)
        => _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({planId.ToString()}))", ct);

    private static void Apply(StudentPlan plan, UpsertPlanRequest request)
    {
        if (plan.Type == CycleType.DayCount)
        {
            plan.DaysPerCycle = request.DaysPerCycle;
            plan.WeekDays = null;
            plan.StartDate = null;
        }
        else
        {
            DaysHelper.TryNormalize(request.WeekDays, out var days);
            plan.WeekDays = days;
            plan.StartDate = request.StartDate;
            plan.DaysPerCycle = null;
        }
    }

    private async Task<Dictionary<Guid, CycleStats>> StatsAsync(List<Guid> cycleIds, CancellationToken ct)
    {
        if (cycleIds.Count == 0) return new Dictionary<Guid, CycleStats>();

        return await _db.CycleDays.AsNoTracking()
            .Where(d => cycleIds.Contains(d.CycleId))
            .GroupBy(d => d.CycleId)
            .Select(g => new
            {
                CycleId = g.Key,
                Counted = g.Count(x => x.IsCounted),
                Off = g.Count(x => x.Kind == DayKind.TeacherOff),
                Makeups = g.Count(x => x.Kind == DayKind.Makeup)
            })
            .ToDictionaryAsync(x => x.CycleId, x => new CycleStats(x.Counted, x.Off, x.Makeups), ct);
    }

    private async Task<Result<PlanDetail>> BuildDetailAsync(Guid planId, Guid? cycleId, CancellationToken ct)
    {
        var row = await _db.StudentPlans.AsNoTracking().Where(p => p.Id == planId).Select(ToRow).FirstOrDefaultAsync(ct);
        if (row is null) return Failures.NotFound<PlanDetail>("Plan");

        var cycles = await _db.TuitionCycles.AsNoTracking()
            .Where(c => c.PlanId == planId)
            .OrderByDescending(c => c.Number)
            .Take(12)
            .ToListAsync(ct);

        var stats = await StatsAsync(cycles.Select(c => c.Id).ToList(), ct);

        var current = cycles.FirstOrDefault(c => c.Status == CycleStatus.Active);
        var selected = cycleId is { } wanted
            ? cycles.FirstOrDefault(c => c.Id == wanted)
            : current ?? cycles.FirstOrDefault();

        if (cycleId is not null && selected is null) return Failures.NotFound<PlanDetail>("Cycle");

        var days = selected is null
            ? new List<CycleDayDto>()
            : await _db.CycleDays.AsNoTracking()
                .Where(d => d.CycleId == selected.Id)
                .OrderBy(d => d.Date)
                .Select(d => new CycleDayDto(d.Id, d.Date, d.Kind, d.IsCounted, d.Note, d.MakeupForDayId))
                .ToListAsync(ct);

        CycleStats? currentStats = null;
        if (current is not null) stats.TryGetValue(current.Id, out currentStats);

        var plan = ToDto(row, current, currentStats, cycles.Count > 0);

        IReadOnlyList<CycleSummary> summaries = cycles
            .Select(c => Summarize(c, stats.TryGetValue(c.Id, out var s) ? s : null, row))
            .ToList();

        return Result<PlanDetail>.Success(new PlanDetail(plan, summaries, selected?.Id, days));
    }

    private static PlanDto ToDto(PlanRow r, TuitionCycle? current, CycleStats? stats, bool hasCycle)
    {
        var state = r.Type == CycleType.Monthly || current is not null
            ? PlanState.Running
            : hasCycle ? PlanState.WaitingForNextDay : PlanState.WaitingForFirstDay;

        return new PlanDto(
            r.Id, r.EnrollmentId, r.StudentId, r.StudentName, r.BatchId, r.BatchName,
            r.Type, r.DaysPerCycle, r.WeekDays, r.StartDate, r.CountStudentAbsent, r.CycleFee, r.IsActive,
            state, current is null ? null : Summarize(current, stats, r));
    }

    private static CycleSummary Summarize(TuitionCycle c, CycleStats? stats, PlanRow plan)
    {
        stats ??= new CycleStats(0, 0, 0);

        int? remaining = plan.Type == CycleType.DayCount && c.TargetDays is { } target
            ? Math.Max(0, target - stats.Counted)
            : null;

        int? scheduled = plan.Type == CycleType.Monthly && c.EndDate is { } end
            ? CycleRules.ScheduledDays(c.StartDate, end, CycleRules.ParseWeekDays(plan.WeekDays))
            : null;

        var pending = plan.Type == CycleType.Monthly ? Math.Max(0, stats.TeacherOff - stats.Makeups) : 0;

        return new CycleSummary(
            c.Id, c.Number, c.StartDate, c.EndDate, c.Status, c.TargetDays,
            stats.Counted, remaining, scheduled, stats.TeacherOff, pending, c.CompletedAt);
    }
}