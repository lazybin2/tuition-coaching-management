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
    public const string SessionWrite = "SessionWrite";
    public const string AlertRead = "AlertRead";
    public const string FeeManage = "FeeManage";
    public const string OnlinePay = "OnlinePay";
    public const string DashboardRead = "DashboardRead";

    public const string AccountCreate = "AccountCreate";
    public const string StudentPortal = "StudentPortal";
    public const string GuardianPortal = "GuardianPortal";
    public const string ConnectionManage = "ConnectionManage";
    public const string PersonalAccount = "PersonalAccount";
    public const string TuitionOwner = "TuitionOwner";
    public const string PlatformAdmin = "PlatformAdmin";
    public const string OwnerOnly = "OwnerOnly";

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

        // Only the owner and the batch teacher manage classes and attendance
        options.AddPolicy(SessionWrite, p => p.RequireRole(owner, teacher));
        options.AddPolicy(AlertRead, p => p.RequireRole(owner, teacher));

        options.AddPolicy(FeeManage, p => p.RequireRole(owner, accountant));
        options.AddPolicy(OnlinePay, p => p.RequireRole(
            owner, accountant, nameof(UserRole.Student), nameof(UserRole.Guardian)));
        // PDF requirement: the dashboard is for the Owner
        options.AddPolicy(DashboardRead, p => p.RequireRole(owner));

        // Handing out passwords is the Owner's job (PDF requirement)
        options.AddPolicy(AccountCreate, p => p.RequireRole(owner));
        // Owner, Staff and the batch teacher connect students and guardians
        options.AddPolicy(ConnectionManage, p => p.RequireRole(owner, staff, teacher));

        // Students and guardians (personal accounts without a workspace)
        options.AddPolicy(PersonalAccount, p => p.RequireRole(
            nameof(UserRole.Student), nameof(UserRole.Guardian)));
        options.AddPolicy(StudentPortal, p => p.RequireRole(nameof(UserRole.Student)));
        options.AddPolicy(GuardianPortal, p => p.RequireRole(nameof(UserRole.Guardian)));
        // Tuition cycles exist only in tuition mode and are run by the teacher (the owner)
        options.AddPolicy(TuitionOwner, p => p
            .RequireRole(owner)
            .RequireClaim("org_type", nameof(OrganizationType.Tuition)));
        // Set directly in the database (IsPlatformAdmin). Nobody can pick it.
        options.AddPolicy(PlatformAdmin, p => p.RequireClaim("admin", "true"));
        // Owner of any workspace (audit log)
        options.AddPolicy(OwnerOnly, p => p.RequireRole(owner));
    }
}