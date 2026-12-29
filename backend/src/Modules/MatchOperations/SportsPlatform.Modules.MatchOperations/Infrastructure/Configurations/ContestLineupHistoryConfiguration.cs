using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Configurations;

/// <summary><c>operations.contest_lineup_revisions</c> (S11 D6): tenant-owned (RLS), append-only. Text, so its bytes stay as written.</summary>
internal sealed class ContestLineupRevisionConfiguration : IEntityTypeConfiguration<ContestLineupRevision>
{
    public void Configure(EntityTypeBuilder<ContestLineupRevision> builder)
    {
        builder.ToTable("contest_lineup_revisions", table =>
        {
            table.HasCheckConstraint("ck_contest_lineup_revisions_revision", "revision > 0 AND rules_version > 0");
            table.HasCheckConstraint("ck_contest_lineup_revisions_kind", $"kind IN ({EnumColumns.SqlList<LineupRevisionKind>()})");
            table.HasCheckConstraint("ck_contest_lineup_revisions_reason", "(kind = 'LATE_CHANGE') = (reason IS NOT NULL)");
            table.HasCheckConstraint("ck_contest_lineup_revisions_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        builder.Property(r => r.Revision).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.Kind).HasConversion(EnumColumns.UpperSnake<LineupRevisionKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.RulesVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.ShortConfirmed).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.CanonicalJson).HasColumnName("canonical_json").HasColumnType("text").IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.Reason).HasMaxLength(ContestScheduleVersion.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.ActorId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.OccurredAt).IsPersonalData(PersonalDataClass.Internal);

        builder.HasIndex(r => new { r.TenantId, r.LineupId, r.Revision }).IsUnique();
    }
}

/// <summary><c>operations.contest_lineup_status_changes</c> (S11 D6): tenant-owned (RLS), append-only.</summary>
internal sealed class ContestLineupStatusChangeConfiguration : IEntityTypeConfiguration<ContestLineupStatusChange>
{
    public void Configure(EntityTypeBuilder<ContestLineupStatusChange> builder)
    {
        builder.ToTable("contest_lineup_status_changes", table =>
        {
            table.HasCheckConstraint(
                "ck_contest_lineup_status_changes_statuses",
                $"from_status IN ({EnumColumns.SqlList<LineupStatus>()}) AND to_status IN ({EnumColumns.SqlList<LineupStatus>()}) AND from_status <> to_status");
            table.HasCheckConstraint("ck_contest_lineup_status_changes_revision", "revision > 0");
            table.HasCheckConstraint("ck_contest_lineup_status_changes_reason", "(to_status = 'DRAFT') = (reason IS NOT NULL)");
            table.HasCheckConstraint("ck_contest_lineup_status_changes_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        builder.Property(c => c.Revision).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.FromStatus).HasConversion(EnumColumns.UpperSnake<LineupStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ToStatus).HasConversion(EnumColumns.UpperSnake<LineupStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Reason).HasMaxLength(ContestScheduleVersion.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ActorId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.OccurredAt).IsPersonalData(PersonalDataClass.Internal);

        builder.HasIndex(c => new { c.TenantId, c.LineupId, c.OccurredAt });
    }
}
