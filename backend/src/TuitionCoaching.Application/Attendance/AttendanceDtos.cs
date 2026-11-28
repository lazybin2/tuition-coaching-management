using FluentValidation;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Attendance;

public record AttendanceMark(Guid StudentId, AttendanceStatus Status);

public record MarkAttendanceRequest(List<AttendanceMark> Marks);

// Status is null when attendance has not been taken yet for this student
public record AttendanceRow(
    Guid StudentId,
    string StudentName,
    AttendanceStatus? Status);

public record AttendanceSheet(
    Guid SessionId,
    Guid BatchId,
    string BatchName,
    DateOnly Date,
    string Topic,
    IReadOnlyList<AttendanceRow> Rows);

public class MarkAttendanceRequestValidator : AbstractValidator<MarkAttendanceRequest>
{
    public MarkAttendanceRequestValidator()
    {
        RuleFor(x => x.Marks).NotEmpty().Must(m => m.Count <= 500)
            .WithMessage("Between 1 and 500 marks are allowed per request.");

        RuleForEach(x => x.Marks).ChildRules(m =>
        {
            m.RuleFor(x => x.StudentId).NotEmpty();
            m.RuleFor(x => x.Status).IsInEnum();
        });

        RuleFor(x => x.Marks)
            .Must(m => m.Select(x => x.StudentId).Distinct().Count() == m.Count)
            .WithMessage("A student cannot appear twice in one request.");
    }
}