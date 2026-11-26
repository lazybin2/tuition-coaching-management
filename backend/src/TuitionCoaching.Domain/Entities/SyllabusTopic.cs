using TuitionCoaching.Domain.Common;

namespace TuitionCoaching.Domain.Entities;

public class SyllabusTopic : TenantEntity
{
    public Guid BatchId { get; set; }
    public Batch Batch { get; set; } = null!;

    public string Chapter { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public bool IsDone { get; set; }
    public DateOnly? DoneDate { get; set; }
}