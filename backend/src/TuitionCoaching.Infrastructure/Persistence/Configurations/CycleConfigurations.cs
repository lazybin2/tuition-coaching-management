using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class StudentPlanConfiguration : IEntityTypeConfiguration<StudentPlan>
{
    public void Configure(EntityTypeBuilder<StudentPlan> b)
    {
        b.ToTable("student_plans");
        b.Property(x => x.WeekDays).HasMaxLength(30);
        b.Property(x => x.CycleFee).HasPrecision(18, 2);

        // One plan per enrollment
        b.HasIndex(x => x.EnrollmentId).IsUnique();

        b.HasOne(x => x.Enrollment)
            .WithMany()
            .HasForeignKey(x => x.EnrollmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class TuitionCycleConfiguration : IEntityTypeConfiguration<TuitionCycle>
{
    public void Configure(EntityTypeBuilder<TuitionCycle> b)
    {
        b.ToTable("tuition_cycles");

        // Cycle numbers never repeat inside one plan, which also stops duplicate roll-forward
        b.HasIndex(x => new { x.PlanId, x.Number }).IsUnique();
        b.HasIndex(x => new { x.PlanId, x.Status });
        b.HasIndex(x => new { x.Status, x.EndDate });

        b.HasOne(x => x.Plan)
            .WithMany()
            .HasForeignKey(x => x.PlanId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class CycleDayConfiguration : IEntityTypeConfiguration<CycleDay>
{
    public void Configure(EntityTypeBuilder<CycleDay> b)
    {
        b.ToTable("cycle_days");
        b.Property(x => x.Note).HasMaxLength(300);

        // One entry per plan per date
        b.HasIndex(x => new { x.PlanId, x.Date }).IsUnique();
        b.HasIndex(x => x.CycleId);
        b.HasIndex(x => x.MakeupForDayId);

        b.HasOne(x => x.Cycle)
            .WithMany()
            .HasForeignKey(x => x.CycleId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}