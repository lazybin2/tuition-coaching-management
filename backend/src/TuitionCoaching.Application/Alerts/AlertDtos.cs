namespace TuitionCoaching.Application.Alerts;

public record AbsenceAlert(
    Guid StudentId,
    string StudentName,
    Guid BatchId,
    string BatchName,
    int ConsecutiveAbsences,
    DateOnly LastAbsentDate);