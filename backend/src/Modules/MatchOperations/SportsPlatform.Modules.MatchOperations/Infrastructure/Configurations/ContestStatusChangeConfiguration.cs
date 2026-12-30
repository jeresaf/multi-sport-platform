using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Configurations;

/// <summary><c>operations.contest_status_changes</c> (S10 D14): tenant-owned (RLS), append-only.</summary>
internal sealed class ContestStatusChangeConfiguration : IEntityTypeConfiguration<ContestStatusChange>
{
    public const string Table = "contest_status_changes";

    public void Configure(EntityTypeBuilder<ContestStatusChange> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint(
                "ck_contest_status_changes_statuses",
                $"from_status IN ({EnumColumns.SqlList<ContestStatus>()}) AND to_status IN ({EnumColumns.SqlList<ContestStatus>()}) AND from_status <> to_status");

            // Only a start, a resume and an end need no reason (S11 D13).
            table.HasCheckConstraint(
                "ck_contest_status_changes_reason",
                "reason IS NOT NULL OR (to_status = 'LIVE' AND from_status <> 'ENDED') OR (from_status = 'LIVE' AND to_status = 'ENDED')");
            table.HasCheckConstraint("ck_contest_status_changes_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        builder.Property(c => c.FromStatus).HasConversion(EnumColumns.UpperSnake<ContestStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ToStatus).HasConversion(EnumColumns.UpperSnake<ContestStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Reason).HasMaxLength(ContestScheduleVersion.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.PublicNote).HasMaxLength(ContestScheduleVersion.PublicNoteMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ActorId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.OccurredAt).IsPersonalData(PersonalDataClass.Internal);

        builder.HasIndex(c => new { c.TenantId, c.ContestId, c.OccurredAt });
    }
}
