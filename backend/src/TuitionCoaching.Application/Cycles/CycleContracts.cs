using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Cycles;

// DayCount: send DaysPerCycle. Monthly: send WeekDays ("Sat,Mon,Wed") and StartDate.
public record UpsertPlanRequest(
    CycleType Type,
    int? DaysPerCycle,
    string? WeekDays,
    DateOnly? StartDate,
    bool CountStudentAbsent,
    decimal CycleFee);

public record RecordDayRequest(DateOnly Date, DayKind Kind, string? Note, Guid? MakeupForDayId);

public record BulkException(Guid PlanId, DayKind Kind);

// Everyone in the batch is recorded as Taught on this date, except the listed exceptions
public record BulkDayRequest(DateOnly Date, List<BulkException>? Exceptions);

public enum PlanState
{
    // DayCount: nothing recorded yet. The first counted day starts cycle 1.
    WaitingForFirstDay = 1,
    Running = 2,

    // DayCount: the last cycle is complete. The next counted day starts a new cycle.
    WaitingForNextDay = 3
}

public record CycleDayDto(Guid Id, DateOnly Date, DayKind Kind, bool IsCounted, string? Note, Guid? MakeupForDayId);

public record CycleSummary(
    Guid Id,
    int Number,
    DateOnly StartDate,
    DateOnly? EndDate,
    CycleStatus Status,
    int? TargetDays,
    int CountedDays,
    int? RemainingDays,
    int? ScheduledDays,
    int TeacherOffDays,
    int PendingMakeups,
    DateTime? CompletedAt);

public record PlanDto(
    Guid Id,
    Guid EnrollmentId,
    Guid StudentId,
    string StudentName,
    Guid BatchId,
    string BatchName,
    CycleType Type,
    int? DaysPerCycle,
    string? WeekDays,
    DateOnly? StartDate,
    bool CountStudentAbsent,
    decimal CycleFee,
    bool IsActive,
    PlanState State,
    CycleSummary? Current);

// Cycles are the last 12. Days belong to SelectedCycleId (default: the active cycle).
public record PlanDetail(
    PlanDto Plan,
    IReadOnlyList<CycleSummary> Cycles,
    Guid? SelectedCycleId,
    IReadOnlyList<CycleDayDto> Days);

public record BulkSkip(Guid PlanId, string StudentName, string Reason);

public record BulkDayResult(DateOnly Date, int Recorded, int CyclesCompleted, IReadOnlyList<BulkSkip> Skipped);

public class PlanListQuery
{
    public Guid? BatchId { get; set; }
    public CycleType? Type { get; set; }
    public bool? IsActive { get; set; } = true;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public class UpsertPlanRequestValidator : AbstractValidator<UpsertPlanRequest>
{
    public UpsertPlanRequestValidator()
    {
        RuleFor(x => x.Type).IsInEnum();

        RuleFor(x => x.CycleFee)
            .GreaterThanOrEqualTo(0).LessThanOrEqualTo(1_000_000)
            .Must(a => decimal.Round(a, 2) == a).WithMessage("Fee can have at most 2 decimal places.");

        When(x => x.Type == CycleType.DayCount, () =>
        {
            RuleFor(x => x.DaysPerCycle)
                .Must(d => d is >= 1 and <= 60)
                .WithMessage("Days per cycle must be between 1 and 60.");
        });

        When(x => x.Type == CycleType.Monthly, () =>
        {
            RuleFor(x => x.WeekDays)
                .Must(d => DaysHelper.TryNormalize(d, out _))
                .WithMessage("Week days must be a comma-separated list of: Sat, Sun, Mon, Tue, Wed, Thu, Fri.");

            RuleFor(x => x.StartDate)
                .Must(d => d is { } v && v >= BdTime.Today.AddDays(-366) && v <= BdTime.Today.AddDays(31))
                .WithMessage("Start date is required (within the last 12 months or the next 31 days).");
        });
    }
}

public class RecordDayRequestValidator : AbstractValidator<RecordDayRequest>
{
    public RecordDayRequestValidator()
    {
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

public class BulkDayRequestValidator : AbstractValidator<BulkDayRequest>
{
    public BulkDayRequestValidator()
    {
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");

        RuleFor(x => x.Exceptions).Cascade(CascadeMode.Stop)
            .Must(e => e is null || e.Count <= 200).WithMessage("At most 200 exceptions are allowed.")
            .Must(e => e is null || e.Select(x => x.PlanId).Distinct().Count() == e.Count)
            .WithMessage("A plan cannot appear twice.")
            .Must(e => e is null || e.All(x => Enum.IsDefined(x.Kind) && x.Kind != DayKind.Makeup))
            .WithMessage("Exceptions must be StudentAbsent, TeacherOff, Holiday or Taught. Makeup is recorded one by one.");
    }
}

public interface ICycleService
{
    Task<Result<PagedResult<PlanDto>>> ListAsync(PlanListQuery query, CancellationToken ct);
    Task<Result<PlanDetail>> GetByEnrollmentAsync(Guid enrollmentId, CancellationToken ct);
    Task<Result<PlanDetail>> GetAsync(Guid planId, Guid? cycleId, CancellationToken ct);

    Task<Result<PlanDetail>> CreateAsync(Guid enrollmentId, UpsertPlanRequest request, CancellationToken ct);
    Task<Result<PlanDetail>> UpdateAsync(Guid planId, UpsertPlanRequest request, CancellationToken ct);
    Task<Result<PlanDetail>> SetActiveAsync(Guid planId, bool isActive, CancellationToken ct);

    Task<Result<PlanDetail>> RecordDayAsync(Guid planId, RecordDayRequest request, CancellationToken ct);
    Task<Result<PlanDetail>> DeleteDayAsync(Guid dayId, CancellationToken ct);
    Task<Result<BulkDayResult>> RecordBulkAsync(Guid batchId, BulkDayRequest request, CancellationToken ct);
}