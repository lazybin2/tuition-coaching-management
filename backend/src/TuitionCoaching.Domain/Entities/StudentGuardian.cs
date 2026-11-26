using TuitionCoaching.Domain.Common;

namespace TuitionCoaching.Domain.Entities;

// Many-to-many link between guardian user accounts and students
public class StudentGuardian : TenantEntity
{
    public Guid GuardianUserId { get; set; }
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
}