using TuitionCoaching.Domain.Common;

namespace TuitionCoaching.Domain.Entities;

public class Student : TenantEntity
{
    // Optional login account for the student
    public Guid? UserId { get; set; }

    public string Name { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string? School { get; set; }
    public string GuardianName { get; set; } = string.Empty;
    public string GuardianPhone { get; set; } = string.Empty;
    public string? GuardianEmail { get; set; }
    public string? PhotoUrl { get; set; }
    public DateOnly AdmissionDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public bool IsActive { get; set; } = true;

    // Long random token for the private guardian report link
    public string ParentToken { get; set; } = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

    public ICollection<Enrollment> Enrollments { get; set; } = new List<Enrollment>();
    public ICollection<StudentGuardian> StudentGuardians { get; set; } = new List<StudentGuardian>();
}