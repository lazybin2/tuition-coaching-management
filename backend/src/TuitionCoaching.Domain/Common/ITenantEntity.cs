namespace TuitionCoaching.Domain.Common;

// Every entity that belongs to one institution implements this.
// The global query filter uses OrganizationId to isolate data.
public interface ITenantEntity
{
    Guid OrganizationId { get; set; }
}