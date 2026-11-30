using Microsoft.AspNetCore.Identity;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Infrastructure.Identity;

// One person = one account. UserName and Email both hold the email address.
// Which institutions the person belongs to is stored in the Membership table, not here.
public class ApplicationUser : IdentityUser<Guid>
{
    public string Name { get; set; } = string.Empty;

    // Null until the person picks a role after registering
    public AccountType? AccountType { get; set; }

    // Never set by the API: it is changed directly in the database
    public bool IsPlatformAdmin { get; set; }

    public bool IsActive { get; set; } = true;

    public string? PhotoUrl { get; set; }
    public string? Address { get; set; }
    public DateOnly? DateOfBirth { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}