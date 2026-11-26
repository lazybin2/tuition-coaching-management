using TuitionCoaching.Domain.Common;

namespace TuitionCoaching.Domain.Entities;

public class Enrollment : TenantEntity
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;

    public Guid BatchId { get; set; }
    public Batch Batch { get; set; } = null!;

    public DateOnly JoinedDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public decimal Discount { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<Fee> Fees { get; set; } = new List<Fee>();
}