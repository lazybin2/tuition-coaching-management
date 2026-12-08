using FluentValidation;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Exams;

public static class ExamTime
{
    // Bangladesh time is UTC+6 (no daylight saving)
    public static DateTime ToUtc(DateOnly date, TimeOnly time)
        => DateTime.SpecifyKind(date.ToDateTime(time).AddHours(-6), DateTimeKind.Utc);
}

public enum ExamPhase
{
    Upcoming = 1,
    Today = 2,
    Ongoing = 3,
    Finished = 4,
    Cancelled = 5
}

// Syllabus = the topics the teacher writes for the students
public record ScheduleExamRequest(
    string Title,
    string? Subject,
    DateOnly Date,
    TimeOnly StartTime,
    int DurationMinutes,
    decimal TotalMarks,
    string? Syllabus,
    string? Location,
    bool Notify = true);

public record UpdateExamScheduleRequest(
    string Title,
    string? Subject,
    DateOnly Date,
    TimeOnly StartTime,
    int DurationMinutes,
    string? Syllabus,
    string? Location,
    bool Notify = true);

public record CancelExamRequest(string? Reason, bool Notify = true);

// StartsAtUtc and SecondsUntilStart are null for an old exam that has no time.
// SecondsUntilStart is null once the exam has started.
public record ExamSlotDto(
    Guid ExamId,
    Guid BatchId,
    string BatchName,
    string Title,
    string? Subject,
    DateOnly Date,
    TimeOnly? StartTime,
    int? DurationMinutes,
    DateTime? StartsAtUtc,
    DateTime? EndsAtUtc,
    long? SecondsUntilStart,
    ExamPhase Phase,
    string? Syllabus,
    string? Location,
    decimal TotalMarks,
    bool IsCancelled,
    bool HasResults);

// A client counts down to StartsAtUtc using ServerTimeUtc, so a wrong phone clock does not matter
public record ExamCalendar(DateTime ServerTimeUtc, IReadOnlyList<ExamSlotDto> Items);

public record PortalExamDto(Guid StudentId, string StudentName, string Institution, ExamSlotDto Exam);

public record PortalExamCalendar(DateTime ServerTimeUtc, IReadOnlyList<PortalExamDto> Items);

public class ExamCalendarQuery
{
    // Default: today to 60 days later
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public Guid? BatchId { get; set; }
    public bool IncludeCancelled { get; set; }
}

public class ScheduleExamRequestValidator : AbstractValidator<ScheduleExamRequest>
{
    public ScheduleExamRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Subject).MaximumLength(100);
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");
        RuleFor(x => x.DurationMinutes).InclusiveBetween(10, 600);
        RuleFor(x => x.TotalMarks)
            .GreaterThan(0).LessThanOrEqualTo(1000)
            .Must(m => decimal.Round(m, 2) == m).WithMessage("Marks can have at most 2 decimal places.");
        RuleFor(x => x.Syllabus).MaximumLength(2000);
        RuleFor(x => x.Location).MaximumLength(200);
    }
}

public class UpdateExamScheduleRequestValidator : AbstractValidator<UpdateExamScheduleRequest>
{
    public UpdateExamScheduleRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Subject).MaximumLength(100);
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");
        RuleFor(x => x.DurationMinutes).InclusiveBetween(10, 600);
        RuleFor(x => x.Syllabus).MaximumLength(2000);
        RuleFor(x => x.Location).MaximumLength(200);
    }
}

public class CancelExamRequestValidator : AbstractValidator<CancelExamRequest>
{
    public CancelExamRequestValidator()
    {
        RuleFor(x => x.Reason).MaximumLength(200);
    }
}

public interface IExamScheduleService
{
    // ----- Owner / Teacher -----
    Task<Result<ExamSlotDto>> CreateAsync(Guid batchId, ScheduleExamRequest request, CancellationToken ct);
    Task<Result<ExamSlotDto>> UpdateAsync(Guid examId, UpdateExamScheduleRequest request, CancellationToken ct);
    Task<Result<ExamSlotDto>> CancelAsync(Guid examId, CancelExamRequest request, CancellationToken ct);
    Task<Result<ExamSlotDto>> GetAsync(Guid examId, CancellationToken ct);
    Task<Result<ExamCalendar>> ListAsync(ExamCalendarQuery query, CancellationToken ct);

    // ----- Student / Guardian (read only) -----
    Task<Result<PortalExamCalendar>> GetStudentCalendarAsync(CancellationToken ct);
    Task<Result<PortalExamCalendar>> GetGuardianCalendarAsync(Guid? studentId, CancellationToken ct);
}