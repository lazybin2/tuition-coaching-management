using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class PaymentTransactionConfiguration : IEntityTypeConfiguration<PaymentTransaction>
{
    public void Configure(EntityTypeBuilder<PaymentTransaction> b)
    {
        b.ToTable("payment_transactions");
        b.Property(x => x.Reference).IsRequired().HasMaxLength(64);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.ChargeCurrency).IsRequired().HasMaxLength(3);
        b.Property(x => x.ProviderSessionId).HasMaxLength(200);
        b.Property(x => x.ProviderTransactionId).HasMaxLength(200);

        // Gateways call back with this reference, so lookup must be fast and unique
        b.HasIndex(x => x.Reference).IsUnique();
        b.HasIndex(x => new { x.FeeId, x.Status });

        b.HasOne(x => x.Fee)
            .WithMany()
            .HasForeignKey(x => x.FeeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}