using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;

namespace SportsPlatform.Modules.Competitions.Infrastructure.Configurations;

/// <summary>
/// <c>competition.rosters</c> (S09 D9): tenant-owned (RLS), one per registration (a unique composite key to it). The
/// edition and the team are the registration's, kept on the roster for the edition's "one roster per person" check and
/// the team's reads; the team is Registry's (no foreign key). The status is <c>INTERNAL</c> (D19).
/// </summary>
internal sealed class RosterConfiguration : IEntityTypeConfiguration<Roster>
{
    public const string Table = "rosters";

    public void Configure(EntityTypeBuilder<Roster> builder)
    {
        builder.ToTable(Table, table =>
            table.HasCheckConstraint("ck_rosters_status", $"status IN ({EnumColumns.SqlList<RosterStatus>()})"));

        builder.Property(r => r.TeamId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(r => r.Status).HasConversion(EnumColumns.UpperSnake<RosterStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.CheckedRulesVersion).IsPersonalData(PersonalDataClass.Internal);

        builder.HasAlternateKey(r => new { r.TenantId, r.Id }).HasName("ak_rosters_tenant_id_id");
        builder.HasOne<Registration>().WithOne()
            .HasForeignKey<Roster>(r => new { r.TenantId, r.RegistrationId })
            .HasPrincipalKey<Registration>(registration => new { registration.TenantId, registration.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Edition>().WithMany()
            .HasForeignKey(r => new { r.TenantId, r.EditionId })
            .HasPrincipalKey(e => new { e.TenantId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(r => r.Entries).WithOne()
            .HasForeignKey(entry => new { entry.TenantId, entry.RosterId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(r => r.Entries).HasField("_entries").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(r => r.StatusHistory).WithOne()
            .HasForeignKey(change => new { change.TenantId, change.RosterId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(r => r.StatusHistory).HasField("_statusHistory").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(r => new { r.TenantId, r.EditionId, r.Status });
        builder.HasIndex(r => new { r.TenantId, r.TeamId });
    }
}

/// <summary>
/// <c>competition.roster_entries</c> (S09 D9): tenant-owned (RLS), each the child of a roster. The person and the
/// membership are Registry's and Team Operations' (no foreign keys). A shirt number is unique among a roster's active
/// entries, and a person is active on one roster of an edition: the use cases check both under
/// <c>competition.rosters:&lt;tenantId&gt;</c> (D22), and a partial unique index backs up the first. The person, number
/// and position are <c>PUBLIC</c> once the roster is (D19); the dates and the removal reason are <c>INTERNAL</c>.
/// </summary>
internal sealed class RosterEntryConfiguration : IEntityTypeConfiguration<RosterEntry>
{
    public const string Table = "roster_entries";
    public const string ShirtNumberIndex = "ux_roster_entries_tenant_id_roster_id_shirt_number_active";
    public const string PersonIndex = "ux_roster_entries_tenant_id_roster_id_person_id_active";

    public void Configure(EntityTypeBuilder<RosterEntry> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_roster_entries_status", $"status IN ({EnumColumns.SqlList<RosterEntryStatus>()})");
            table.HasCheckConstraint("ck_roster_entries_shirt_number", "shirt_number IS NULL OR shirt_number ~ '^[0-9]{1,3}$'");
            table.HasCheckConstraint(
                "ck_roster_entries_removal",
                "(status = 'REMOVED') = (removed_on IS NOT NULL AND removal_reason IS NOT NULL)");
        });

        builder.Property(e => e.PersonId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(e => e.MembershipId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.ShirtNumber).HasMaxLength(RosterEntry.ShirtNumberMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(e => e.Position).HasMaxLength(RosterEntry.PositionMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(e => e.Status).HasConversion(EnumColumns.UpperSnake<RosterEntryStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.AddedOn).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.RemovedOn).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.RemovalReason).HasMaxLength(RosterEntry.RemovalReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);

        builder.HasAlternateKey(e => new { e.TenantId, e.Id }).HasName("ak_roster_entries_tenant_id_id");
        builder.HasIndex(e => new { e.TenantId, e.RosterId, e.ShirtNumber }).IsUnique()
            .HasFilter("status = 'ACTIVE' AND shirt_number IS NOT NULL")
            .HasDatabaseName(ShirtNumberIndex);
        builder.HasIndex(e => new { e.TenantId, e.RosterId, e.PersonId }).IsUnique()
            .HasFilter("status = 'ACTIVE'")
            .HasDatabaseName(PersonIndex);
        builder.HasIndex(e => new { e.TenantId, e.PersonId });
    }
}

/// <summary><c>competition.roster_status_changes</c> (S09 D9): append-only (migration <c>AppendOnly</c>), tenant-owned (RLS).</summary>
internal sealed class RosterStatusChangeConfiguration : IEntityTypeConfiguration<RosterStatusChange>
{
    public const string Table = "roster_status_changes";

    public void Configure(EntityTypeBuilder<RosterStatusChange> builder)
    {
        var statuses = EnumColumns.SqlList<RosterStatus>();
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_roster_status_changes_from_status", $"from_status IN ({statuses})");
            table.HasCheckConstraint("ck_roster_status_changes_to_status", $"to_status IN ({statuses})");
            table.HasCheckConstraint("ck_roster_status_changes_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        // The history and reasons are INTERNAL (D19).
        builder.Property(c => c.FromStatus).HasConversion(EnumColumns.UpperSnake<RosterStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ToStatus).HasConversion(EnumColumns.UpperSnake<RosterStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Reason).HasMaxLength(RosterStatusChange.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20);

        builder.HasIndex(c => new { c.TenantId, c.RosterId, c.OccurredAt });
    }
}
