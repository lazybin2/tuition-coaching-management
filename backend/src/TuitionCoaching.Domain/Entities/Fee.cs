using TuitionCoaching.Domain.Common;

namespace TuitionCoaching.Domain.Entities;

public class Fee : TenantEntity
{
    public Guid EnrollmentId { get; set; }
    // Set for fees created by a tuition cycle. Null for calendar-month fees.
    public Guid? CycleId { get; set; }
    public Enrollment Enrollment { get; set; } = null!;

    // First day of the month, e.g. 2026-11-01
    public DateOnly Month { get; set; }

    public decimal Amount { get; set; }
    public decimal Discount { get; set; }
    public DateOnly DueDate { get; set; }

    public ICollection<Payment> Payments { get; set; } = new List<Payment>();
}