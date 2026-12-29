using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Configurations;

/// <summary><c>operations.contest_lineups</c> (S11 D6): tenant-owned (RLS), <c>INTERNAL</c> (D20), one per side of a contest.</summary>
internal sealed class ContestLineupConfiguration : IEntityTypeConfiguration<ContestLineup>
{
    public const string Table = "contest_lineups";

    public void Configure(EntityTypeBuilder<ContestLineup> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_contest_lineups_side", $"side IN ({EnumColumns.SqlList<ContestSide>()})");
            table.HasCheckConstraint("ck_contest_lineups_status", $"status IN ({EnumColumns.SqlList<LineupStatus>()})");
            table.HasCheckConstraint("ck_contest_lineups_revision", "(revision = 0 AND rules_version IS NULL AND status = 'DRAFT') OR (revision > 0 AND rules_version > 0)");
            table.HasCheckConstraint("ck_contest_lineups_short_confirmed", "NOT short_confirmed OR status <> 'DRAFT'");
        });

        builder.Property(l => l.Side).HasConversion(EnumColumns.UpperSnake<ContestSide>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(l => l.RegistrationId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(l => l.TeamId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(l => l.Status).HasConversion(EnumColumns.UpperSnake<LineupStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);

        builder.Property(l => l.Revision).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(l => l.RulesVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(l => l.ShortConfirmed).IsPersonalData(PersonalDataClass.Internal);

        // Only a published contest has lineups, and those are never deleted.
        builder.HasOne<Contest>().WithMany()
            .HasForeignKey(l => new { l.TenantId, l.ContestId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .HasConstraintName("fk_contest_lineups_contests")
            .OnDelete(DeleteBehavior.Restrict);

        // The current selection: a save replaces its rows.
        builder.HasMany(l => l.Players).WithOne()
            .HasForeignKey(p => new { p.TenantId, p.LineupId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .HasConstraintName("fk_contest_lineup_players_contest_lineups")
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(l => l.Players).HasField("_players").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(l => l.Staff).WithOne()
            .HasForeignKey(s => new { s.TenantId, s.LineupId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .HasConstraintName("fk_contest_lineup_staff_contest_lineups")
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(l => l.Staff).HasField("_staff").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(l => l.Revisions).WithOne()
            .HasForeignKey(r => new { r.TenantId, r.LineupId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .HasConstraintName("fk_contest_lineup_revisions_contest_lineups")
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(l => l.Revisions).HasField("_revisions").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(l => l.StatusChanges).WithOne()
            .HasForeignKey(c => new { c.TenantId, c.LineupId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .HasConstraintName("fk_contest_lineup_status_changes_contest_lineups")
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(l => l.StatusChanges).HasField("_statusChanges").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(l => new { l.TenantId, l.ContestId, l.Side }).IsUnique();
    }
}

/// <summary><c>operations.contest_lineup_players</c> (S11 D6): a person once, and a shirt number once, in a lineup.</summary>
internal sealed class ContestLineupPlayerConfiguration : IEntityTypeConfiguration<ContestLineupPlayer>
{
    public void Configure(EntityTypeBuilder<ContestLineupPlayer> builder)
    {
        builder.ToTable("contest_lineup_players", table =>
        {
            table.HasCheckConstraint("ck_contest_lineup_players_role", $"role IN ({EnumColumns.SqlList<LineupRole>()})");
            table.HasCheckConstraint("ck_contest_lineup_players_sequence", "sequence > 0");
        });

        builder.Property(p => p.PersonId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(p => p.RosterEntryId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(p => p.Role).HasConversion(EnumColumns.UpperSnake<LineupRole>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(p => p.ShirtNumber).HasMaxLength(ContestLineupPlayer.ShirtNumberMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(p => p.Position).HasMaxLength(Contest.CodeMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(p => p.SpecialRoles).IsPersonalData(PersonalDataClass.Internal);

        builder.HasIndex(p => new { p.TenantId, p.LineupId, p.PersonId }).IsUnique();
        builder.HasIndex(p => new { p.TenantId, p.LineupId, p.ShirtNumber }).IsUnique().HasFilter("shirt_number IS NOT NULL");
    }
}

/// <summary><c>operations.contest_lineup_staff</c> (S11 D6): a person once in each role.</summary>
internal sealed class ContestLineupStaffConfiguration : IEntityTypeConfiguration<ContestLineupStaff>
{
    public void Configure(EntityTypeBuilder<ContestLineupStaff> builder)
    {
        builder.ToTable("contest_lineup_staff", table => table.HasCheckConstraint("ck_contest_lineup_staff_sequence", "sequence > 0"));

        builder.Property(s => s.PersonId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(s => s.Role).HasMaxLength(Contest.CodeMaxLength).IsPersonalData(PersonalDataClass.Internal);

        builder.HasIndex(s => new { s.TenantId, s.LineupId, s.PersonId, s.Role }).IsUnique();
    }
}
