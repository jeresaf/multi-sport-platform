using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Configurations;

/// <summary><c>operations.contest_readiness_overrides</c> (S11 D11): tenant-owned (RLS), append-only, a check once for each schedule version.</summary>
internal sealed class ContestReadinessOverrideConfiguration : IEntityTypeConfiguration<ContestReadinessOverride>
{
    public void Configure(EntityTypeBuilder<ContestReadinessOverride> builder)
    {
        builder.ToTable("contest_readiness_overrides", table =>
        {
            table.HasCheckConstraint("ck_contest_readiness_overrides_check_code", "check_code IN ('LINEUPS_APPROVED', 'OFFICIALS_MINIMUM', 'VENUE_SET')");
            table.HasCheckConstraint("ck_contest_readiness_overrides_schedule_version", "schedule_version > 0");
            table.HasCheckConstraint("ck_contest_readiness_overrides_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        builder.Property(o => o.ScheduleVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.Check).HasColumnName("check_code").HasConversion(EnumColumns.UpperSnake<ContestCheck>()).HasMaxLength(30)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.Reason).HasMaxLength(ContestScheduleVersion.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.ActorId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.OccurredAt).IsPersonalData(PersonalDataClass.Internal);

        builder.HasOne<Contest>().WithMany()
            .HasForeignKey(o => new { o.TenantId, o.ContestId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .HasConstraintName("fk_contest_readiness_overrides_contests")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(o => new { o.TenantId, o.ContestId, o.ScheduleVersion, o.Check }).IsUnique()
            .HasDatabaseName("ix_contest_readiness_overrides_once");
    }
}
