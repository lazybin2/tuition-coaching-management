using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Infrastructure.Identity;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class ConnectionRequestConfiguration : IEntityTypeConfiguration<ConnectionRequest>
{
    public void Configure(EntityTypeBuilder<ConnectionRequest> b)
    {
        b.ToTable("connection_requests");

        // One row per (student, person, kind). A re-request after decline reuses the same row.
        b.HasIndex(x => new { x.StudentId, x.TargetUserId, x.Kind }).IsUnique();

        // "My requests" is looked up by the target person
        b.HasIndex(x => new { x.TargetUserId, x.Status });

        b.HasOne(x => x.Student)
            .WithMany()
            .HasForeignKey(x => x.StudentId)
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => x.TargetUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}