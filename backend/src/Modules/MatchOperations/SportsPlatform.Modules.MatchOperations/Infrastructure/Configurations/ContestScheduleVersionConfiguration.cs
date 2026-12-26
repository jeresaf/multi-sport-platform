using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Configurations;

/// <summary><c>operations.contest_schedule_versions</c> (S10 D13): tenant-owned (RLS), append-only.</summary>
internal sealed class ContestScheduleVersionConfiguration : IEntityTypeConfiguration<ContestScheduleVersion>
{
    public const string Table = "contest_schedule_versions";

    public void Configure(EntityTypeBuilder<ContestScheduleVersion> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint(
                "ck_contest_schedule_versions_version",
                "version >= 1 AND (version = 1) = (reason IS NULL) AND (version > 1 OR public_note IS NULL)");
            table.HasCheckConstraint("ck_contest_schedule_versions_schedule", "planned_end_at >= starts_at");
            table.HasCheckConstraint("ck_contest_schedule_versions_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        builder.Property(v => v.Version).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(v => v.StartsAt).IsPersonalData(PersonalDataClass.Public);
        builder.Property(v => v.TimeZone).HasMaxLength(Contest.TimeZoneMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(v => v.LocalDate).IsPersonalData(PersonalDataClass.Public);
        builder.Property(v => v.PlannedEndAt).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(v => v.VenueId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(v => v.Reason).HasMaxLength(ContestScheduleVersion.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(v => v.PublicNote).HasMaxLength(ContestScheduleVersion.PublicNoteMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(v => v.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(v => v.ActorId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(v => v.OccurredAt).IsPersonalData(PersonalDataClass.Internal);

        builder.HasIndex(v => new { v.TenantId, v.ContestId, v.Version }).IsUnique();

        // For the public day (D21): what is on that day, and the nearest days with fixtures.
        builder.HasIndex(v => new { v.TenantId, v.LocalDate });
    }
}
