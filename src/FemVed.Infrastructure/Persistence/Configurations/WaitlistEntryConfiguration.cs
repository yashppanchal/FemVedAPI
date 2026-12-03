using FemVed.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FemVed.Infrastructure.Persistence.Configurations;

/// <summary>EF Core Fluent API configuration for <see cref="WaitlistEntry"/> → <c>waitlist_entries</c>.</summary>
internal sealed class WaitlistEntryConfiguration : IEntityTypeConfiguration<WaitlistEntry>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<WaitlistEntry> builder)
    {
        builder.ToTable("waitlist_entries");

        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        builder.Property(w => w.Email).HasColumnName("email").HasMaxLength(254).IsRequired();
        builder.Property(w => w.Source).HasColumnName("source").HasMaxLength(50);
        builder.Property(w => w.CountryCode).HasColumnName("country_code").HasMaxLength(5);
        builder.Property(w => w.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("NOW()");

        builder.HasIndex(w => w.Email).IsUnique().HasDatabaseName("uq_waitlist_entries_email");
        builder.HasIndex(w => w.CreatedAt).HasDatabaseName("idx_waitlist_entries_created_at");
    }
}
