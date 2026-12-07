using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// A teacher-defined column of the daily report of one batch
public class ReportColumn : TenantEntity
{
    public Guid BatchId { get; set; }
    public string Name { get; set; } = string.Empty;

    // Lower-case name, used to keep names unique inside a batch
    public string NameKey { get; set; } = string.Empty;

    public ReportColumnType Type { get; set; }

    // When true, the guardian may fill this column
    public bool GuardianCanEdit { get; set; }

    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

// One student, one batch, one date
public class DailyReport : TenantEntity
{
    public Guid BatchId { get; set; }
    public Guid StudentId { get; set; }
    public DateOnly Date { get; set; }

    // Null means "no record", never "no"
    public bool? HomeworkDone { get; set; }
    public bool? StudyDone { get; set; }
    public string? Remark { get; set; }

    // Set when the teacher saves. A row made only by a guardian keeps this null.
    public DateTime? TeacherFilledAt { get; set; }
    public Guid? FilledBy { get; set; }

    public ICollection<ReportValue> Values { get; set; } = new List<ReportValue>();
}

public class ReportValue : TenantEntity
{
    public Guid DailyReportId { get; set; }
    public DailyReport DailyReport { get; set; } = null!;

    public Guid ColumnId { get; set; }

    public bool? BoolValue { get; set; }
    public decimal? NumberValue { get; set; }
    public string? TextValue { get; set; }

    public bool ByGuardian { get; set; }
}