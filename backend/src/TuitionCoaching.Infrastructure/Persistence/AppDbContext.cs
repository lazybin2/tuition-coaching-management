using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Infrastructure.Identity;

namespace TuitionCoaching.Infrastructure.Persistence;

public class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    private readonly ICurrentUserService _currentUser;

    public AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUserService currentUser)
        : base(options)
    {
        _currentUser = currentUser;
    }

    // Read by the global query filter. Must be an instance property
    // so EF re-evaluates it for every DbContext instance (every request).
    public Guid? CurrentOrganizationId => _currentUser.OrganizationId;

    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<StudentGuardian> StudentGuardians => Set<StudentGuardian>();
    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<ClassSession> ClassSessions => Set<ClassSession>();
    public DbSet<Attendance> Attendances => Set<Attendance>();
    public DbSet<Fee> Fees => Set<Fee>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<SyllabusTopic> SyllabusTopics => Set<SyllabusTopic>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Exam> Exams => Set<Exam>();
    public DbSet<ExamTopic> ExamTopics => Set<ExamTopic>();
    public DbSet<ExamResult> ExamResults => Set<ExamResult>();
    public DbSet<ExamTopicMark> ExamTopicMarks => Set<ExamTopicMark>();
    public DbSet<ConnectionRequest> ConnectionRequests => Set<ConnectionRequest>();
    public DbSet<StudentPlan> StudentPlans => Set<StudentPlan>();
    public DbSet<TuitionCycle> TuitionCycles => Set<TuitionCycle>();
    public DbSet<CycleDay> CycleDays => Set<CycleDay>();
    public DbSet<ReportColumn> ReportColumns => Set<ReportColumn>();
    public DbSet<DailyReport> DailyReports => Set<DailyReport>();
    public DbSet<ReportValue> ReportValues => Set<ReportValue>();
    public DbSet<InboxItem> InboxItems => Set<InboxItem>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<ReminderSetting> ReminderSettings => Set<ReminderSetting>();
    public DbSet<CustomReminder> CustomReminders => Set<CustomReminder>();
    public DbSet<ReportSchedule> ReportSchedules => Set<ReportSchedule>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        builder.Entity<ApplicationUser>(b =>
        {
            b.Property(x => x.Name).IsRequired().HasMaxLength(200);
            b.Property(x => x.PhotoUrl).HasMaxLength(500);
            b.Property(x => x.Address).HasMaxLength(500);
        });

        // Apply the tenant filter to every entity that implements ITenantEntity
        var tenantTypes = builder.Model.GetEntityTypes()
            .Where(t => typeof(ITenantEntity).IsAssignableFrom(t.ClrType))
            .Select(t => t.ClrType)
            .ToList();

        var method = typeof(AppDbContext).GetMethod(
            nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

        foreach (var type in tenantTypes)
        {
            method.MakeGenericMethod(type).Invoke(this, new object[] { builder });
        }
    }

    private void ApplyTenantFilter<T>(ModelBuilder builder) where T : class, ITenantEntity
    {
        // Strict filter: if there is no organization in the token, nothing is returned.
        // Public or system code must call IgnoreQueryFilters() explicitly.
        builder.Entity<T>().HasQueryFilter(e => e.OrganizationId == CurrentOrganizationId);
        builder.Entity<T>().HasIndex(e => e.OrganizationId);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = DateTime.UtcNow;
            }
        }

        // Automatically stamp the organization on new tenant records
        foreach (var entry in ChangeTracker.Entries<ITenantEntity>())
        {
            if (entry.State == EntityState.Added
                && entry.Entity.OrganizationId == Guid.Empty
                && _currentUser.OrganizationId.HasValue)
            {
                entry.Entity.OrganizationId = _currentUser.OrganizationId.Value;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}