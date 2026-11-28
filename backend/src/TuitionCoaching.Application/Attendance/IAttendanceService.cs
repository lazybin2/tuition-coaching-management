using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Attendance;

public interface IAttendanceService
{
    Task<Result<AttendanceSheet>> GetSheetAsync(Guid sessionId, CancellationToken ct);
    Task<Result<AttendanceSheet>> MarkAsync(Guid sessionId, MarkAttendanceRequest request, CancellationToken ct);
}