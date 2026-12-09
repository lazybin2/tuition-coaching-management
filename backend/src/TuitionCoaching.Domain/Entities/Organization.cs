using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

public class Organization : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public OrganizationType Type { get; set; }
    public string Phone { get; set; } = string.Empty;
    public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
    // Percentage off the fee of the 2nd child onward of one guardian (0 = off)
    public decimal SiblingDiscountPercent { get; set; }
}