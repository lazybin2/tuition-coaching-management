using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// BatchId = null means the whole institution (a holiday)
public class ClassHoliday : TenantEntity
{
    public Guid? BatchId { get; set; }
    public DateOnly Date { get; set; }
    public HolidayKind Kind { get; set; }
    public string? Reason { get; set; }
    public Guid? CreatedBy { get; set; }

    // Set when the day trackers of the students were updated
    public DateTime? AppliedAt { get; set; }
}