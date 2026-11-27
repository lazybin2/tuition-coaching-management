using Microsoft.AspNetCore.Authorization;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.API.Authorization;

public static class Policies
{
    public const string CoachingOwner = "CoachingOwner";
    public const string StudentRead = "StudentRead";
    public const string StudentWrite = "StudentWrite";
    public const string BatchRead = "BatchRead";
    public const string BatchWrite = "BatchWrite";
    public const string EnrollmentWrite = "EnrollmentWrite";
    public const string EnrollmentRead = "EnrollmentRead";

    public static void Configure(AuthorizationOptions options)
    {
        var owner = nameof(UserRole.Owner);
        var teacher = nameof(UserRole.Teacher);
        var accountant = nameof(UserRole.Accountant);
        var staff = nameof(UserRole.Staff);

        // Staff management exists only in coaching mode
        options.AddPolicy(CoachingOwner, p => p
            .RequireRole(owner)
            .RequireClaim("org_type", nameof(OrganizationType.Coaching)));

        options.AddPolicy(StudentRead, p => p.RequireRole(owner, staff, teacher));
        options.AddPolicy(StudentWrite, p => p.RequireRole(owner, staff));

        options.AddPolicy(BatchRead, p => p.RequireRole(owner, staff, teacher, accountant));
        options.AddPolicy(BatchWrite, p => p.RequireRole(owner, teacher));

        options.AddPolicy(EnrollmentWrite, p => p.RequireRole(owner, staff));
        options.AddPolicy(EnrollmentRead, p => p.RequireRole(owner, staff, teacher));
    }
}