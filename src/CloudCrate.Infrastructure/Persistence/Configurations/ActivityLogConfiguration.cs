using CloudCrate.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CloudCrate.Infrastructure.Persistence.Configurations;

public sealed class ActivityLogConfiguration : IEntityTypeConfiguration<ActivityLog>
{
    public void Configure(EntityTypeBuilder<ActivityLog> builder)
    {
        builder.ToTable("activity_logs");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedOnAdd();
        builder.Property(a => a.EnvironmentName).HasMaxLength(100);
        builder.Property(a => a.Type).HasConversion<string>().HasMaxLength(64).IsRequired();
        builder.Property(a => a.Severity).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(a => a.Message).HasMaxLength(1000).IsRequired();
        builder.Property(a => a.DetailsJson).HasColumnType("jsonb");

        builder.HasIndex(a => a.CreatedAt);
        builder.HasIndex(a => new { a.EnvironmentId, a.CreatedAt });
        builder.HasIndex(a => a.Type);

        builder.HasOne<EnvironmentEntity>()
            .WithMany()
            .HasForeignKey(a => a.EnvironmentId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
