using TuitionCoaching.Domain.Common;

namespace TuitionCoaching.Domain.Entities;

// Named ClassSession to avoid clash with built-in session concepts
public class ClassSession : TenantEntity
{
    public Guid BatchId { get; set; }
    public Batch Batch { get; set; } = null!;

    public DateOnly Date { get; set; }
    public string Topic { get; set; } = string.Empty;
    public string? Homework { get; set; }
    public string? Note { get; set; }

    // User who took the class
    public Guid? TakenBy { get; set; }

    public ICollection<Attendance> Attendances { get; set; } = new List<Attendance>();
}