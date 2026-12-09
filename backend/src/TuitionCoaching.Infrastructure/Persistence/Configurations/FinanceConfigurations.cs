using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Infrastructure.Identity;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class TeacherPayConfiguration : IEntityTypeConfiguration<TeacherPay>
{
    public void Configure(EntityTypeBuilder<TeacherPay> b)
    {
        b.ToTable("teacher_pays");
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Percent).HasPrecision(5, 2);

        // One pay setup per person per workspace
        b.HasIndex(x => new { x.OrganizationId, x.UserId }).IsUnique();

        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class SalaryRecordConfiguration : IEntityTypeConfiguration<SalaryRecord>
{
    public void Configure(EntityTypeBuilder<SalaryRecord> b)
    {
        b.ToTable("salary_records");
        b.Property(x => x.Rate).HasPrecision(18, 2);
        b.Property(x => x.Percent).HasPrecision(5, 2);
        b.Property(x => x.FeeBase).HasPrecision(18, 2);
        b.Property(x => x.Calculated).HasPrecision(18, 2);
        b.Property(x => x.Adjustment).HasPrecision(18, 2);
        b.Property(x => x.AdjustmentNote).HasMaxLength(200);

        // One salary per person per month, which also stops a double "generate"
        b.HasIndex(x => new { x.OrganizationId, x.UserId, x.Month }).IsUnique();
        b.HasIndex(x => new { x.OrganizationId, x.Month });

        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class SalaryPaymentConfiguration : IEntityTypeConfiguration<SalaryPayment>
{
    public void Configure(EntityTypeBuilder<SalaryPayment> b)
    {
        b.ToTable("salary_payments");
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Reference).HasMaxLength(100);
        b.Property(x => x.Note).HasMaxLength(200);
        b.HasIndex(x => new { x.OrganizationId, x.PaidOn });

        b.HasOne(x => x.SalaryRecord)
            .WithMany(r => r.Payments)
            .HasForeignKey(x => x.SalaryRecordId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> b)
    {
        b.ToTable("expenses");
        b.Property(x => x.Title).IsRequired().HasMaxLength(120);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Note).HasMaxLength(300);
        b.HasIndex(x => new { x.OrganizationId, x.Date });
    }
}

public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("audit_logs");
        b.Property(x => x.Role).HasMaxLength(30);
        b.Property(x => x.EntityType).IsRequired().HasMaxLength(60);

        b.HasIndex(x => new { x.OrganizationId, x.CreatedAt });
        b.HasIndex(x => new { x.OrganizationId, x.EntityType, x.EntityId });
    }
}