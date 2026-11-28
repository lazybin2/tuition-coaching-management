using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Dashboard;

public interface IDashboardService
{
    // month = null means the current month (Bangladesh time)
    Task<Result<DashboardDto>> GetAsync(DateOnly? month, CancellationToken ct);
}