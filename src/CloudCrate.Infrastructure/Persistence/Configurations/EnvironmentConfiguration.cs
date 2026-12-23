using CloudCrate.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CloudCrate.Infrastructure.Persistence.Configurations;

public sealed class EnvironmentConfiguration : IEntityTypeConfiguration<EnvironmentEntity>
{
    public void Configure(EntityTypeBuilder<EnvironmentEntity> builder)
    {
        builder.ToTable("environments");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Name).HasMaxLength(100).IsRequired();
        builder.Property(e => e.Namespace).HasMaxLength(63).IsRequired();
        builder.Property(e => e.ApplicationId).HasMaxLength(64).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(500);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.LastError).HasMaxLength(2000);
        builder.Property(e => e.LastErrorCategory).HasConversion<string>().HasMaxLength(64);
        builder.Property(e => e.Version).IsRowVersion().HasColumnName("xmin");

        builder.HasIndex(e => e.Namespace).IsUnique();
        builder.HasIndex(e => e.Name).IsUnique().HasFilter("\"status\" <> 'Deleted'");
        builder.HasIndex(e => e.Status);
        builder.HasIndex(e => e.ExpiresAt);
        builder.HasIndex(e => e.CreatedAt);

        builder.HasOne<ApplicationEntity>()
            .WithMany()
            .HasForeignKey(e => e.ApplicationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationVersion>()
            .WithMany()
            .HasForeignKey(e => e.ApplicationVersionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
