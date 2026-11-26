using Microsoft.AspNetCore.Identity;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Infrastructure.Identity;

// Login account for every role (Owner, Teacher, Student, Guardian...).
// UserName stores the phone number.
// NOTE: This class intentionally does NOT implement ITenantEntity,
// because login must find a user before the organization is known.
public class ApplicationUser : IdentityUser<Guid>
{
    public string Name { get; set; } = string.Empty;
    public Guid OrganizationId { get; set; }
    public UserRole Role { get; set; }
    public bool MustChangePassword { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}