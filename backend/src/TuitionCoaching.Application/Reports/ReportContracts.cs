using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Reports;

// ---------- Columns ----------

public record CreateColumnRequest(string Name, ReportColumnType Type, bool GuardianCanEdit);
public record UpdateColumnRequest(string Name, bool GuardianCanEdit, bool IsActive, int SortOrder);

public record ColumnDto(Guid Id, string Name, ReportColumnType Type, bool GuardianCanEdit, bool IsActive, int SortOrder);

// ---------- Values ----------

// YesNo column: send BoolValue. Number column: NumberValue. Text column: TextValue.
// Sending all three as null clears the value.
public record ValueInput(Guid ColumnId, bool? BoolValue, decimal? NumberValue, string? TextValue);

public record ValueDto(Guid ColumnId, bool? BoolValue, decimal? NumberValue, string? TextValue, bool ByGuardian);

// ---------- Teacher: save and bulk ----------

public record EntryInput(Guid StudentId, bool? HomeworkDone, bool? StudyDone, string? Remark, List<ValueInput>? Values);

public record SaveReportsRequest(DateOnly Date, List<EntryInput> Entries);

// A null field in an exception means "use the default"
public record BulkReportException(Guid StudentId, bool? HomeworkDone, bool? StudyDone, string? Remark);

// Everyone gets the defaults, except the listed students.
// Students whose report the teacher already saved are skipped unless Overwrite is true.
public record BulkReportRequest(
    DateOnly Date,
    bool HomeworkDone,
    bool StudyDone,
    List<ValueInput>? ColumnDefaults,
    List<BulkReportException>? Exceptions,
    bool Overwrite);

public record BulkReportResult(DateOnly Date, int Created, int Updated, int SkippedAlreadyFilled);

// ---------- Teacher: day sheet ----------

public record BoardRow(
    Guid StudentId,
    string StudentName,
    bool Filled,
    bool? HomeworkDone,
    bool? StudyDone,
    string? Remark,
    IReadOnlyList<ValueDto> Values,
    AttendanceStatus? Attendance,
    int? CycleCounted,
    int? CycleTarget);

public record ReportBoard(
    Guid BatchId,
    string BatchName,
    DateOnly Date,
    IReadOnlyList<ColumnDto> Columns,
    IReadOnlyList<BoardRow> Rows,
    int FilledCount,
    int TotalCount);

public record UnfilledStudent(Guid StudentId, string Name);

public record UnfilledBatch(Guid BatchId, string BatchName, int Total, int Unfilled, IReadOnlyList<UnfilledStudent> Students);

// ---------- Student / guardian view and graph data ----------

public record StudentReportDay(
    DateOnly Date,
    bool? HomeworkDone,
    bool? StudyDone,
    string? Remark,
    AttendanceStatus? Attendance,
    IReadOnlyList<ValueDto> Values,
    bool TeacherFilled);

public record ReportSummary(
    int Days,
    int HomeworkYes,
    int HomeworkNo,
    decimal HomeworkPercent,
    int StudyYes,
    int StudyNo,
    decimal StudyPercent,
    int AttendancePresent,
    int AttendanceAbsent,
    int AttendanceLate);

public record SeriesPoint(DateOnly Date, decimal Value);

public record NumberSeries(Guid ColumnId, string Name, IReadOnlyList<SeriesPoint> Points);

public record BatchReportView(
    Guid BatchId,
    string BatchName,
    IReadOnlyList<ColumnDto> Columns,
    IReadOnlyList<StudentReportDay> Days,
    ReportSummary Summary,
    IReadOnlyList<NumberSeries> NumberSeries);

public record StudentReportView(
    Guid StudentId,
    string StudentName,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<BatchReportView> Batches);

public class ReportRangeQuery
{
    // Default: the last 30 days
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}

public record GuardianSaveRequest(Guid BatchId, DateOnly Date, List<ValueInput> Values);

// ---------- Validators ----------

public class CreateColumnRequestValidator : AbstractValidator<CreateColumnRequest>
{
    public CreateColumnRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(60);
        RuleFor(x => x.Type).IsInEnum();
    }
}

public class UpdateColumnRequestValidator : AbstractValidator<UpdateColumnRequest>
{
    public UpdateColumnRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(60);
        RuleFor(x => x.SortOrder).InclusiveBetween(0, 1000);
    }
}

public class SaveReportsRequestValidator : AbstractValidator<SaveReportsRequest>
{
    public SaveReportsRequestValidator()
    {
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");

        RuleFor(x => x.Entries).Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(e => e.Count <= 200).WithMessage("At most 200 students can be saved at once.")
            .Must(e => e.Select(x => x.StudentId).Distinct().Count() == e.Count)
            .WithMessage("A student cannot appear twice.");

        RuleForEach(x => x.Entries).ChildRules(e =>
        {
            e.RuleFor(x => x.StudentId).NotEmpty();
            e.RuleFor(x => x.Remark).MaximumLength(300);
            e.RuleFor(x => x.Values).Must(v => v is null || v.Count <= 20)
                .WithMessage("Too many values for one student.");
        });
    }
}

public class BulkReportRequestValidator : AbstractValidator<BulkReportRequest>
{
    public BulkReportRequestValidator()
    {
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");

        RuleFor(x => x.ColumnDefaults).Must(v => v is null || v.Count <= 20)
            .WithMessage("Too many column defaults.");

        RuleFor(x => x.Exceptions).Cascade(CascadeMode.Stop)
            .Must(e => e is null || e.Count <= 200).WithMessage("At most 200 exceptions are allowed.")
            .Must(e => e is null || e.Select(x => x.StudentId).Distinct().Count() == e.Count)
            .WithMessage("A student cannot appear twice.");

        RuleForEach(x => x.Exceptions!).ChildRules(e =>
        {
            e.RuleFor(x => x.StudentId).NotEmpty();
            e.RuleFor(x => x.Remark).MaximumLength(300);
        }).When(x => x.Exceptions is not null);
    }
}

public class GuardianSaveRequestValidator : AbstractValidator<GuardianSaveRequest>
{
    public GuardianSaveRequestValidator()
    {
        RuleFor(x => x.BatchId).NotEmpty();
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");
        RuleFor(x => x.Values).Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(v => v.Count <= 20).WithMessage("Too many values.");
    }
}

public interface IReportService
{
    // ----- Owner / Teacher -----
    Task<Result<IReadOnlyList<ColumnDto>>> ListColumnsAsync(Guid batchId, CancellationToken ct);
    Task<Result<ColumnDto>> CreateColumnAsync(Guid batchId, CreateColumnRequest request, CancellationToken ct);
    Task<Result<ColumnDto>> UpdateColumnAsync(Guid columnId, UpdateColumnRequest request, CancellationToken ct);

    Task<Result<ReportBoard>> GetBoardAsync(Guid batchId, DateOnly? date, CancellationToken ct);
    Task<Result<ReportBoard>> SaveAsync(Guid batchId, SaveReportsRequest request, CancellationToken ct);
    Task<Result<BulkReportResult>> BulkAsync(Guid batchId, BulkReportRequest request, CancellationToken ct);
    Task<Result<IReadOnlyList<UnfilledBatch>>> GetUnfilledAsync(DateOnly? date, bool onlyScheduled, CancellationToken ct);
    Task<Result<StudentReportView>> GetForStaffAsync(Guid studentId, ReportRangeQuery query, CancellationToken ct);

    // ----- Student / Guardian (read only, except the guardian-editable columns) -----
    Task<Result<StudentReportView>> GetMineAsync(Guid studentId, ReportRangeQuery query, CancellationToken ct);
    Task<Result<StudentReportView>> GetChildAsync(Guid studentId, ReportRangeQuery query, CancellationToken ct);
    Task<Result<StudentReportView>> GuardianSaveAsync(Guid studentId, GuardianSaveRequest request, CancellationToken ct);
}