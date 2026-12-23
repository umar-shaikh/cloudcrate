using CloudCrate.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CloudCrate.Infrastructure.Persistence.Configurations;

public sealed class ProvisioningOperationConfiguration : IEntityTypeConfiguration<ProvisioningOperation>
{
    public void Configure(EntityTypeBuilder<ProvisioningOperation> builder)
    {
        builder.ToTable("provisioning_operations");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Kind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(o => o.ErrorCategory).HasConversion<string>().HasMaxLength(64);
        builder.Property(o => o.LastError).HasMaxLength(2000);

        builder.HasIndex(o => o.EnvironmentId)
            .IsUnique()
            .HasFilter("\"status\" IN ('Pending', 'Running')");
        builder.HasIndex(o => new { o.Status, o.AvailableAt });
        builder.HasIndex(o => o.CreatedAt);

        builder.HasOne<EnvironmentEntity>()
            .WithMany()
            .HasForeignKey(o => o.EnvironmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
