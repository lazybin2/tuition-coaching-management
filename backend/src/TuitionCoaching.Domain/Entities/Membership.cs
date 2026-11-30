using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// One person can belong to many workspaces (institutions) with a different role in each.
// This table is NOT tenant filtered: login must find a user's workspaces before any is chosen.
public class Membership : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid OrganizationId { get; set; }

    // Owner, Teacher, Accountant or Staff
    public UserRole Role { get; set; }

    public bool IsActive { get; set; } = true;
}