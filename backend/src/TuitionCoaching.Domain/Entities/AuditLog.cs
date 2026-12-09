using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// Not tenant filtered (it is read by workspace, by hand). Rows are never changed or deleted by the app.
public class AuditLog : BaseEntity
{
    public Guid OrganizationId { get; set; }

    // Null = the system itself (background job, payment gateway callback)
    public Guid? UserId { get; set; }
    public string? Role { get; set; }

    public AuditAction Action { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }

    // JSON. Created/Deleted: the values. Updated: each field as { before, after }.
    public string Changes { get; set; } = "{}";
}