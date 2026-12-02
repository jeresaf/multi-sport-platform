using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

namespace SportsPlatform.Modules.TeamOperations.Infrastructure.Configurations;

/// <summary>
/// <c>teamops.player_memberships</c> (S08 D2): tenant-owned (RLS). The team and the person are Registry's and the
/// variant a Sports Configuration code (no foreign keys: other modules' schemas, ADR-0001). At most one open membership
/// per team and person (<see cref="OpenIndex"/>, partial on <c>end_date IS NULL</c>). A membership is <c>ENDED</c> exactly
/// when it has an end date and an end reason. Team, person, dates, position, shirt number, loan flag and status are
/// <c>PUBLIC</c>; the end reason and note and the source are <c>INTERNAL</c> (D18).
/// </summary>
internal sealed class PlayerMembershipConfiguration : IEntityTypeConfiguration<PlayerMembership>
{
    public const string Table = "player_memberships";
    public const string OpenIndex = "ux_player_memberships_tenant_id_team_id_person_id_open";

    public void Configure(EntityTypeBuilder<PlayerMembership> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_player_memberships_status", $"status IN ({EnumColumns.SqlList<PlayerMembershipStatus>()})");
            table.HasCheckConstraint("ck_player_memberships_source", $"source IN ({EnumColumns.SqlList<MembershipSource>()})");
            table.HasCheckConstraint(
                "ck_player_memberships_end_reason", $"end_reason IN ({EnumColumns.SqlList<MembershipEndReason>()})");
            table.HasCheckConstraint("ck_player_memberships_variant", "variant <> ''");
            table.HasCheckConstraint("ck_player_memberships_position", "position <> ''");
            table.HasCheckConstraint("ck_player_memberships_shirt_number", $"shirt_number ~ '^[0-9]{{1,{ShirtNumbers.MaxLength}}}$'");
            table.HasCheckConstraint("ck_player_memberships_dates", "end_date IS NULL OR end_date >= start_date");
            table.HasCheckConstraint(
                "ck_player_memberships_ended",
                "(status = 'ENDED' AND end_date IS NOT NULL AND end_reason IS NOT NULL) " +
                "OR (status <> 'ENDED' AND end_date IS NULL AND end_reason IS NULL AND end_note IS NULL)");
            table.HasCheckConstraint("ck_player_memberships_end_note", "end_reason <> 'OTHER' OR end_note IS NOT NULL");
        });

        builder.Property(m => m.TeamId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(m => m.PersonId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(m => m.Variant).HasMaxLength(PlayerMembership.VariantMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(m => m.StartDate).IsPersonalData(PersonalDataClass.Public);
        builder.Property(m => m.EndDate).IsPersonalData(PersonalDataClass.Public);
        builder.Property(m => m.Status).HasConversion(EnumColumns.UpperSnake<PlayerMembershipStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);
        builder.Property(m => m.EndReason).HasConversion(EnumColumns.UpperSnake<MembershipEndReason>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(m => m.EndNote).HasMaxLength(PlayerMembership.EndNoteMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(m => m.Position).HasMaxLength(PlayerMembership.PositionMaxLength).IsPersonalData(PersonalDataClass.Public);

        // "C": compared exactly, byte by byte ("0" and "00" differ, D7).
        builder.Property(m => m.ShirtNumber).HasMaxLength(ShirtNumbers.MaxLength).UseCollation("C")
            .IsPersonalData(PersonalDataClass.Public);
        builder.Property(m => m.IsLoan).IsPersonalData(PersonalDataClass.Public);
        builder.Property(m => m.Source).HasConversion(EnumColumns.UpperSnake<MembershipSource>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Ignore(m => m.IsOpen);

        builder.HasAlternateKey(m => new { m.TenantId, m.Id }).HasName("ak_player_memberships_tenant_id_id");
        builder.HasMany(m => m.StatusHistory).WithOne()
            .HasForeignKey(c => new { c.TenantId, c.MembershipId })
            .HasPrincipalKey(m => new { m.TenantId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(m => m.StatusHistory).HasField("_statusHistory").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(m => new { m.TenantId, m.TeamId, m.PersonId }).IsUnique().HasFilter("end_date IS NULL")
            .HasDatabaseName(OpenIndex);

        // A team's list, past members included (D17); the concurrency rule reads a person's memberships in a variant
        // (D6), and a person's history all of them (T4).
        builder.HasIndex(m => new { m.TenantId, m.TeamId });
        builder.HasIndex(m => new { m.TenantId, m.PersonId, m.Variant });
    }
}

/// <summary>
/// <c>teamops.player_membership_status_changes</c> (S08 D2): append-only (migration <c>AppendOnly</c>), tenant-owned
/// (RLS), <c>INTERNAL</c> (D18).
/// </summary>
internal sealed class PlayerMembershipStatusChangeConfiguration : IEntityTypeConfiguration<PlayerMembershipStatusChange>
{
    public const string Table = "player_membership_status_changes";

    public void Configure(EntityTypeBuilder<PlayerMembershipStatusChange> builder)
    {
        var statuses = EnumColumns.SqlList<PlayerMembershipStatus>();
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_player_membership_status_changes_from_status", $"from_status IN ({statuses})");
            table.HasCheckConstraint("ck_player_membership_status_changes_to_status", $"to_status IN ({statuses})");
            table.HasCheckConstraint(
                "ck_player_membership_status_changes_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        builder.Property(c => c.FromStatus).HasConversion(EnumColumns.UpperSnake<PlayerMembershipStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ToStatus).HasConversion(EnumColumns.UpperSnake<PlayerMembershipStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Reason).HasMaxLength(PlayerMembershipStatusChange.ReasonMaxLength)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20);

        builder.HasIndex(c => new { c.TenantId, c.MembershipId, c.OccurredAt });
    }
}
