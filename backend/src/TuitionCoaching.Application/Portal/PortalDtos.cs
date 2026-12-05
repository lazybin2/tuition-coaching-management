using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Portal;

public record ChildSummary(Guid StudentId, string Name, string ClassName, string Institution, string? PhotoUrl);

public record BatchAttendance(
    Guid BatchId,
    string BatchName,
    string Subject,
    int Present,
    int Absent,
    int Late,
    int Total,
    decimal AttendancePercent);

public record RecentClass(DateOnly Date, string BatchName, string Topic, string? Homework, AttendanceStatus? Status);

public record ReportFee(
    Guid FeeId,
    DateOnly Month,
    string BatchName,
    decimal NetAmount,
    decimal Paid,
    decimal Balance,
    DateOnly DueDate,
    bool IsOverdue);

public record StudentReport(
    Guid StudentId,
    string Name,
    string ClassName,
    string? School,
    string Institution,
    DateOnly GeneratedOn,
    IReadOnlyList<BatchAttendance> Attendance,
    IReadOnlyList<RecentClass> RecentClasses,
    IReadOnlyList<ReportFee> Fees,
    decimal TotalDue);