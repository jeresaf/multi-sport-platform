using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Configurations;

/// <summary>
/// <c>operations.fixture_generation_runs</c> (S10 D5): append-only (migration <c>AppendOnly</c>), tenant-owned (RLS).
/// <c>INTERNAL</c> (D22).
/// </summary>
internal sealed class FixtureGenerationRunConfiguration : IEntityTypeConfiguration<FixtureGenerationRun>
{
    public const string Table = "fixture_generation_runs";

    public void Configure(EntityTypeBuilder<FixtureGenerationRun> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_fixture_generation_runs_rules_version", "rules_version >= 1");
            table.HasCheckConstraint(
                "ck_fixture_generation_runs_counts",
                "contests_created >= 0 AND drafts_removed >= 0 AND contests_created + drafts_removed > 0");
            table.HasCheckConstraint(
                "ck_fixture_generation_runs_hashes",
                "output_hash ~ '^sha256:[0-9a-f]{64}$' AND draw_output_hash ~ '^sha256:[0-9a-f]{64}$'");
            table.HasCheckConstraint("ck_fixture_generation_runs_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        builder.Property(r => r.EditionId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.DrawId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.DrawOutputHash).HasMaxLength(FixtureGenerationRun.HashMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.RulesVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.ContestsCreated).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.DraftsRemoved).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.OutputHash).HasMaxLength(FixtureGenerationRun.HashMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.ActorId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.OccurredAt).IsPersonalData(PersonalDataClass.Internal);

        builder.HasIndex(r => new { r.TenantId, r.EditionId, r.OccurredAt });
    }
}
