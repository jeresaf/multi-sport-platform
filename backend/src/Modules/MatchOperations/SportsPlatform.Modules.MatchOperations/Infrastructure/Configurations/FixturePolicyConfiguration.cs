using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Configurations;

/// <summary>
/// <c>operations.fixture_policies</c> (S10 D11): tenant-owned (RLS), one row per tenant, absent until the first change.
/// <c>INTERNAL</c> (D22).
/// </summary>
internal sealed class FixturePolicyConfiguration : IEntityTypeConfiguration<FixturePolicy>
{
    public const string Table = "fixture_policies";

    public void Configure(EntityTypeBuilder<FixturePolicy> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_fixture_policies_entrant_conflict", $"entrant_conflict IN ({EnumColumns.SqlList<ConflictHandling>()})");
            table.HasCheckConstraint(
                "ck_fixture_policies_entrant_gap_minutes", $"entrant_gap_minutes BETWEEN 0 AND {FixtureRules.EntrantGapMaxMinutes}");
            table.HasCheckConstraint("ck_fixture_policies_venue_conflict", $"venue_conflict IN ({EnumColumns.SqlList<ConflictHandling>()})");
            table.HasCheckConstraint(
                "ck_fixture_policies_venue_buffer_minutes", $"venue_buffer_minutes BETWEEN 0 AND {FixtureRules.VenueBufferMaxMinutes}");
        });

        builder.Property(p => p.EntrantConflict).HasConversion(EnumColumns.UpperSnake<ConflictHandling>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(p => p.EntrantGapMinutes).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(p => p.VenueConflict).HasConversion(EnumColumns.UpperSnake<ConflictHandling>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(p => p.VenueBufferMinutes).IsPersonalData(PersonalDataClass.Internal);

        builder.HasIndex(p => p.TenantId).IsUnique().HasDatabaseName("ux_fixture_policies_tenant_id");
    }
}
