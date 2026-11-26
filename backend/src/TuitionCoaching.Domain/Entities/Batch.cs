using TuitionCoaching.Domain.Common;

namespace TuitionCoaching.Domain.Entities;

public class Batch : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;

    // Teacher is a user account
    public Guid? TeacherId { get; set; }

    // Example: "Sat,Mon,Wed"
    public string Days { get; set; } = string.Empty;
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }

    // Money always uses decimal
    public decimal MonthlyFee { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<Enrollment> Enrollments { get; set; } = new List<Enrollment>();
    public ICollection<ClassSession> ClassSessions { get; set; } = new List<ClassSession>();
    public ICollection<SyllabusTopic> SyllabusTopics { get; set; } = new List<SyllabusTopic>();
}