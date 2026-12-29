using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Configurations;

/// <summary>
/// <c>operations.contests</c> (S10 D2): tenant-owned (RLS). A pairing has at most one contest that isn't cancelled
/// (<see cref="PairingIndex"/>). What a published contest shows fans is <c>PUBLIC</c>, the rest <c>INTERNAL</c> (D22).
/// </summary>
internal sealed class ContestConfiguration : IEntityTypeConfiguration<Contest>
{
    public const string Table = "contests";
    public const string PairingIndex = "ux_contests_tenant_id_pairing_id";

    public void Configure(EntityTypeBuilder<Contest> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_contests_shape", $"shape IN ({EnumColumns.SqlList<ContestShape>()})");
            table.HasCheckConstraint("ck_contests_source", $"source IN ({EnumColumns.SqlList<ContestSource>()})");
            table.HasCheckConstraint("ck_contests_publication", $"publication IN ({EnumColumns.SqlList<FixturePublication>()})");
            table.HasCheckConstraint("ck_contests_status", $"status IN ({EnumColumns.SqlList<ContestStatus>()})");
            table.HasCheckConstraint("ck_contests_places", "stage_position >= 1 AND round_number >= 1 AND sequence >= 1");
            table.HasCheckConstraint(
                "ck_contests_pairing",
                "(pairing_id IS NULL) = (pairing_code IS NULL) AND (source = 'MANUAL' OR pairing_id IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_contests_schedule",
                "num_nulls(starts_at, time_zone, local_date, planned_end_at) IN (0, 4) AND planned_end_at >= starts_at");

            // A draft hasn't started, has no versions and was never published. A published one has a schedule, except while
            // postponed or when cancelled since: its versions keep the last one (D14).
            table.HasCheckConstraint(
                "ck_contests_published",
                "(publication = 'DRAFT' AND status = 'NOT_STARTED' AND published_at IS NULL AND schedule_version IS NULL) " +
                "OR (publication = 'PUBLISHED' AND published_at IS NOT NULL AND schedule_version IS NOT NULL AND schedule_version >= 1 " +
                "AND ((status = 'POSTPONED' AND starts_at IS NULL) OR status = 'CANCELLED' OR (status <> 'POSTPONED' AND starts_at IS NOT NULL)))");

            // What the start fixes comes at once, never before it, and always while it is being played (S11 D12). One that is over
            // may lack it: past results are entered by hand.
            table.HasCheckConstraint(
                "ck_contests_started",
                "num_nulls(started_at, rules_version, coverage) IN (0, 3) " +
                "AND (started_at IS NULL OR status NOT IN ('NOT_STARTED', 'DELAYED', 'POSTPONED', 'CANCELLED')) " +
                "AND (started_at IS NOT NULL OR status NOT IN ('LIVE', 'INTERRUPTED', 'SUSPENDED'))");
            table.HasCheckConstraint("ck_contests_ended", "ended_at IS NULL OR (started_at IS NOT NULL AND ended_at >= started_at)");
            table.HasCheckConstraint("ck_contests_rules_version", "rules_version >= 1");
            table.HasCheckConstraint("ck_contests_coverage", $"coverage IN ({EnumColumns.SqlList<CoverageLevel>()})");
        });
        builder.HasAlternateKey(c => new { c.TenantId, c.Id }).HasName("ak_contests_tenant_id_id");

        builder.Property(c => c.CompetitionId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.EditionId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.Variant).HasMaxLength(Contest.CodeMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.Shape).HasConversion(EnumColumns.UpperSnake<ContestShape>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Source).HasConversion(EnumColumns.UpperSnake<ContestSource>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.DrawId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.StageId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.StagePosition).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.StageCode).HasMaxLength(Contest.CodeMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.RoundId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.RoundNumber).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.RoundCode).HasMaxLength(Contest.CodeMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.PairingId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.PairingCode).HasMaxLength(Contest.CodeMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Sequence).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Publication).HasConversion(EnumColumns.UpperSnake<FixturePublication>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.PublishedAt).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Status).HasConversion(EnumColumns.UpperSnake<ContestStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.StartsAt).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.TimeZone).HasMaxLength(Contest.TimeZoneMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.LocalDate).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.PlannedEndAt).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.VenueId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.ScheduleVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.StartedAt).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.EndedAt).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.RulesVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Coverage).HasConversion(EnumColumns.UpperSnake<CoverageLevel>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);

        // Deleted with its contest: only drafts are ever deleted (D4, AR-18).
        builder.HasMany(c => c.Participants).WithOne()
            .HasForeignKey(p => new { p.TenantId, p.ContestId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .HasConstraintName("fk_contest_participants_contests")
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Participants).HasField("_participants").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(c => c.ScheduleVersions).WithOne()
            .HasForeignKey(v => new { v.TenantId, v.ContestId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .HasConstraintName("fk_contest_schedule_versions_contests")
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(c => c.ScheduleVersions).HasField("_scheduleVersions").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(c => c.StatusChanges).WithOne()
            .HasForeignKey(s => new { s.TenantId, s.ContestId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .HasConstraintName("fk_contest_status_changes_contests")
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(c => c.StatusChanges).HasField("_statusChanges").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(c => new { c.TenantId, c.PairingId }).IsUnique().HasFilter("status <> 'CANCELLED'").HasDatabaseName(PairingIndex);
        builder.HasIndex(c => new { c.TenantId, c.EditionId, c.StagePosition, c.RoundNumber });

        // For conflicts (D10), which look at the days around a fixture across the tenant's editions.
        builder.HasIndex(c => new { c.TenantId, c.StartsAt, c.PlannedEndAt });
    }
}

/// <summary><c>operations.contest_participants</c> (S10 D2): tenant-owned (RLS), a contest's two sides.</summary>
internal sealed class ContestParticipantConfiguration : IEntityTypeConfiguration<ContestParticipant>
{
    public const string Table = "contest_participants";

    public void Configure(EntityTypeBuilder<ContestParticipant> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_contest_participants_side", $"side IN ({EnumColumns.SqlList<ContestSide>()})");
            table.HasCheckConstraint("ck_contest_participants_kind", $"kind IN ({EnumColumns.SqlList<ParticipantKind>()})");
            table.HasCheckConstraint(
                "ck_contest_participants_reference",
                "(kind = 'ENTRANT' AND registration_id IS NOT NULL AND team_id IS NOT NULL AND source_pairing_code IS NULL) " +
                "OR (kind <> 'ENTRANT' AND registration_id IS NULL AND team_id IS NULL AND source_pairing_code IS NOT NULL)");
        });

        builder.Property(p => p.Side).HasConversion(EnumColumns.UpperSnake<ContestSide>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);
        builder.Property(p => p.Kind).HasConversion(EnumColumns.UpperSnake<ParticipantKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);
        builder.Property(p => p.RegistrationId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(p => p.TeamId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(p => p.SourcePairingCode).HasMaxLength(Contest.CodeMaxLength).IsPersonalData(PersonalDataClass.Public);

        builder.HasIndex(p => new { p.TenantId, p.ContestId, p.Side }).IsUnique();
        builder.HasIndex(p => new { p.TenantId, p.TeamId });
    }
}
