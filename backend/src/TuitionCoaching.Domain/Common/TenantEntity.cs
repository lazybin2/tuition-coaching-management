namespace TuitionCoaching.Domain.Common;

// Base class for tenant-owned tables
public abstract class TenantEntity : BaseEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
}