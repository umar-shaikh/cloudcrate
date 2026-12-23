using CloudCrate.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CloudCrate.Infrastructure.Persistence.Configurations;

public sealed class ApplicationVersionConfiguration : IEntityTypeConfiguration<ApplicationVersion>
{
    public void Configure(EntityTypeBuilder<ApplicationVersion> builder)
    {
        builder.ToTable("application_versions");
        builder.HasKey(v => v.Id);
        builder.Property(v => v.ApplicationId).HasMaxLength(64).IsRequired();
        builder.Property(v => v.Version).HasMaxLength(32).IsRequired();
        builder.Property(v => v.ImageRepository).HasMaxLength(300).IsRequired();
        builder.Property(v => v.ImageTag).HasMaxLength(128).IsRequired();
        builder.Property(v => v.CpuRequest).HasMaxLength(32).IsRequired();
        builder.Property(v => v.MemoryRequest).HasMaxLength(32).IsRequired();
        builder.Property(v => v.CpuLimit).HasMaxLength(32).IsRequired();
        builder.Property(v => v.MemoryLimit).HasMaxLength(32).IsRequired();
        builder.Property(v => v.HealthPath).HasMaxLength(200).IsRequired();
        builder.Property(v => v.ReadinessPath).HasMaxLength(200).IsRequired();

        builder.HasIndex(v => new { v.ApplicationId, v.Version }).IsUnique();
    }
}
