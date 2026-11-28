using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Alerts;

public interface IAlertService
{
    // Students absent in their last N classes in a row (default 3)
    Task<Result<IReadOnlyList<AbsenceAlert>>> GetAbsenceAlertsAsync(int threshold, CancellationToken ct);
}