using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Portal;

public interface IPortalService
{
    // Student: the student records connected to my account (one per workspace)
    Task<Result<IReadOnlyList<ChildSummary>>> ListMyRecordsAsync(CancellationToken ct);
    Task<Result<StudentReport>> GetMyReportAsync(Guid studentId, CancellationToken ct);

    // Guardian: my children
    Task<Result<IReadOnlyList<ChildSummary>>> ListChildrenAsync(CancellationToken ct);
    Task<Result<StudentReport>> GetChildReportAsync(Guid studentId, CancellationToken ct);

    // Public: the private link a guardian receives (no login)
    Task<Result<StudentReport>> GetReportByTokenAsync(string token, CancellationToken ct);

    // Owner / Staff view of one student's report (used to send it to the guardian)
    Task<Result<StudentReport>> GetReportForStaffAsync(Guid studentId, CancellationToken ct);
}