using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Infrastructure.Persistence.Configurations;

public class DealConfiguration : IEntityTypeConfiguration<Deal>
{
    public void Configure(EntityTypeBuilder<Deal> builder)
    {
        builder.ToTable("deals");
        builder.HasKey(d => d.Id);

        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);

        builder.HasOne<Property>().WithMany().HasForeignKey(d => d.PropertyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(d => d.CreatedBy).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(d => d.DealParticipants)
            .WithOne(p => p.Deal)
            .HasForeignKey(p => p.DealId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(d => d.DealParticipants)
            .HasField("_dealParticipants")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(d => new { d.Status, d.ClosingDate });

        // Plain FK index, named explicitly so EF keeps it next to the partial index below
        // (otherwise EF treats the partial index as covering the FK and drops this one).
        builder.HasIndex(d => d.PropertyId, "ix_deals_property_id")
            .HasDatabaseName("ix_deals_property_id");

        // At most one open deal per property. CreateDealHandler checks this first for a clear
        // message; this index is the guarantee when two requests race. Closed and Cancelled are
        // final states, so a deal can never re-open and break it later.
        // HasDatabaseName is required: the snake_case convention ignores the model name given above,
        // and GlobalExceptionHandler matches violations by this exact database name.
        builder.HasIndex(d => d.PropertyId, DatabaseNames.OpenDealPerPropertyIndex)
            .HasDatabaseName(DatabaseNames.OpenDealPerPropertyIndex)
            .IsUnique()
            .HasFilter($"status NOT IN ('{DealStatusEnum.Closed}', '{DealStatusEnum.Cancelled}')");

        // Optimistic concurrency: Npgsql maps a uint row version to the xmin system column,
        // so no real column is added. Updates include "WHERE xmin = @original".
        builder.Property<uint>(DatabaseNames.RowVersion).IsRowVersion();

        builder.Ignore(d => d.DomainEvents);
    }
}
