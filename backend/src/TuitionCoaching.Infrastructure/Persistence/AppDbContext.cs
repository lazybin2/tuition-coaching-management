using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;

namespace TuitionCoaching.Infrastructure.Persistence;

public class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>, IDataProtectionKeyContext
{
    // Entities written to the audit log. AuditAdded = false skips "created" rows (bulk-made records).
    // Skip = properties that must never appear in the log (secrets).
    private static readonly Dictionary<Type, (bool AuditAdded, string[] Skip)> Audited = new()
    {
        [typeof(Student)] = (true, new[] { "ParentToken" }),
        [typeof(Batch)] = (true, Array.Empty<string>()),
        [typeof(Enrollment)] = (true, Array.Empty<string>()),
        [typeof(Fee)] = (false, Array.Empty<string>()),
        [typeof(Payment)] = (true, Array.Empty<string>()),
        [typeof(Expense)] = (true, Array.Empty<string>()),
        [typeof(TeacherPay)] = (true, Array.Empty<string>()),
        [typeof(SalaryRecord)] = (true, Array.Empty<string>()),
        [typeof(SalaryPayment)] = (true, Array.Empty<string>()),
        [typeof(Membership)] = (true, Array.Empty<string>()),
        [typeof(Organization)] = (true, Array.Empty<string>()),
        [typeof(StudentPlan)] = (true, Array.Empty<string>()),
        [typeof(Exam)] = (true, Array.Empty<string>()),
        [typeof(Exam)] = (true, Array.Empty<string>()),
        [typeof(ClassHoliday)] = (true, Array.Empty<string>())
    };

    private static readonly HashSet<string> AlwaysSkip = new() { "Id", "CreatedAt", "UpdatedAt", "OrganizationId" };

    public static IReadOnlyList<string> AuditedTypeNames { get; } =
        Audited.Keys.Select(t => t.Name).OrderBy(n => n).ToList();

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
    public DbSet<TeacherPay> TeacherPays => Set<TeacherPay>();
    public DbSet<SalaryRecord> SalaryRecords => Set<SalaryRecord>();
    public DbSet<SalaryPayment> SalaryPayments => Set<SalaryPayment>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ClassHoliday> ClassHolidays => Set<ClassHoliday>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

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

        // Audit rows are saved in the same transaction as the change itself
        WriteAudit();

        return base.SaveChangesAsync(cancellationToken);
    }

    // =====================================================================
    // Audit log
    // =====================================================================

    private void WriteAudit()
    {
        var userId = _currentUser.UserId;
        var role = _currentUser.Role;
        var rows = new List<AuditLog>();

        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (!Audited.TryGetValue(entry.Entity.GetType(), out var rule)) continue;
            if (entry.State == EntityState.Added && !rule.AuditAdded) continue;

            var orgId = entry.Entity switch
            {
                ITenantEntity t => t.OrganizationId,
                Membership m => m.OrganizationId,
                Organization o => o.Id,
                _ => Guid.Empty
            };

            if (orgId == Guid.Empty || entry.Entity is not BaseEntity baseEntity) continue;

            var changes = new Dictionary<string, object?>();

            foreach (var p in entry.Properties)
            {
                var name = p.Metadata.Name;
                if (AlwaysSkip.Contains(name) || rule.Skip.Contains(name)) continue;

                if (entry.State == EntityState.Modified)
                {
                    if (!p.IsModified || Equals(p.OriginalValue, p.CurrentValue)) continue;
                    changes[name] = new { before = Render(p.OriginalValue), after = Render(p.CurrentValue) };
                }
                else
                {
                    var value = entry.State == EntityState.Added ? p.CurrentValue : p.OriginalValue;
                    if (value is null) continue;
                    changes[name] = Render(value);
                }
            }

            // Nothing meaningful changed (for example only a secret or UpdatedAt)
            if (changes.Count == 0) continue;

            var json = JsonSerializer.Serialize(changes);
            if (json.Length > 8000) json = "{\"note\":\"too large to store\"}";

            rows.Add(new AuditLog
            {
                OrganizationId = orgId,
                UserId = userId,
                Role = role,
                Action = entry.State switch
                {
                    EntityState.Added => AuditAction.Created,
                    EntityState.Modified => AuditAction.Updated,
                    _ => AuditAction.Deleted
                },
                EntityType = entry.Entity.GetType().Name,
                EntityId = baseEntity.Id,
                Changes = json
            });
        }

        if (rows.Count > 0) AuditLogs.AddRange(rows);
    }

    private static string? Render(object? value)
    {
        if (value is null) return null;

        var text = value switch
        {
            DateTime d => d.ToString("O", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimeOnly t => t.ToString("HH:mm", CultureInfo.InvariantCulture),
            decimal m => m.ToString("0.##", CultureInfo.InvariantCulture),
            _ => value.ToString()
        } ?? string.Empty;

        return text.Length > 200 ? text[..200] + "..." : text;
    }
}