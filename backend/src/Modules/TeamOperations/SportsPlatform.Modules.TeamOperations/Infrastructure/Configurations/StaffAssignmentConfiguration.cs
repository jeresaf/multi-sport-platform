using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;

namespace SportsPlatform.Modules.TeamOperations.Infrastructure.Configurations;

/// <summary>
/// <c>teamops.staff_assignments</c> (S08 D10): tenant-owned (RLS). The team and the person are Registry's, the variant
/// and role Sports Configuration codes (no foreign keys, ADR-0001). At most one open assignment per team, person and role
/// (<see cref="OpenIndex"/>, the backstop of the lock's date check). Team, person, role, dates and status are
/// <c>PUBLIC</c>; the end reason and note and the source are <c>INTERNAL</c> (D18). No loans: never <c>LOAN_RETURNED</c>.
/// </summary>
internal sealed class StaffAssignmentConfiguration : IEntityTypeConfiguration<StaffAssignment>
{
    public const string Table = "staff_assignments";
    public const string OpenIndex = "ux_staff_assignments_tenant_id_team_id_person_id_role_open";

    public void Configure(EntityTypeBuilder<StaffAssignment> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_staff_assignments_status", $"status IN ({EnumColumns.SqlList<StaffAssignmentStatus>()})");
            table.HasCheckConstraint("ck_staff_assignments_source", $"source IN ({EnumColumns.SqlList<MembershipSource>()})");
            table.HasCheckConstraint(
                "ck_staff_assignments_end_reason",
                $"end_reason IN ({EndReasons()})");
            table.HasCheckConstraint("ck_staff_assignments_variant", "variant <> ''");
            table.HasCheckConstraint("ck_staff_assignments_role", "role <> ''");
            table.HasCheckConstraint("ck_staff_assignments_dates", "end_date IS NULL OR end_date >= start_date");
            table.HasCheckConstraint(
                "ck_staff_assignments_ended",
                "(status = 'ENDED' AND end_date IS NOT NULL AND end_reason IS NOT NULL) " +
                "OR (status <> 'ENDED' AND end_date IS NULL AND end_reason IS NULL AND end_note IS NULL)");
            table.HasCheckConstraint("ck_staff_assignments_end_note", "end_reason <> 'OTHER' OR end_note IS NOT NULL");
        });

        builder.Property(a => a.TeamId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(a => a.PersonId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(a => a.Variant).HasMaxLength(StaffAssignment.VariantMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(a => a.Role).HasMaxLength(StaffAssignment.RoleMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(a => a.StartDate).IsPersonalData(PersonalDataClass.Public);
        builder.Property(a => a.EndDate).IsPersonalData(PersonalDataClass.Public);
        builder.Property(a => a.Status).HasConversion(EnumColumns.UpperSnake<StaffAssignmentStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);
        builder.Property(a => a.EndReason).HasConversion(EnumColumns.UpperSnake<MembershipEndReason>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(a => a.EndNote).HasMaxLength(StaffAssignment.EndNoteMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(a => a.Source).HasConversion(EnumColumns.UpperSnake<MembershipSource>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Ignore(a => a.IsOpen);

        builder.HasAlternateKey(a => new { a.TenantId, a.Id }).HasName("ak_staff_assignments_tenant_id_id");
        builder.HasMany(a => a.StatusHistory).WithOne()
            .HasForeignKey(c => new { c.TenantId, c.AssignmentId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(a => a.StatusHistory).HasField("_statusHistory").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(a => new { a.TenantId, a.TeamId, a.PersonId, a.Role }).IsUnique().HasFilter("end_date IS NULL")
            .HasDatabaseName(OpenIndex);

        // A team's staff (D17) and a person's history (T4).
        builder.HasIndex(a => new { a.TenantId, a.TeamId });
        builder.HasIndex(a => new { a.TenantId, a.PersonId });
    }

    // The membership end reasons a staff assignment takes: all but LOAN_RETURNED (owner, S08-T2 plan).
    private static string EndReasons() => string.Join(
        ", ",
        Enum.GetValues<MembershipEndReason>().Where(StaffAssignment.IsEndReason)
            .Select(reason => $"'{MessageSerialization.EnumNamingPolicy.ConvertName(reason.ToString())}'"));
}

/// <summary>
/// <c>teamops.staff_assignment_status_changes</c> (S08 D10): append-only (migration <c>AppendOnly</c>), tenant-owned
/// (RLS), <c>INTERNAL</c> (D18).
/// </summary>
internal sealed class StaffAssignmentStatusChangeConfiguration : IEntityTypeConfiguration<StaffAssignmentStatusChange>
{
    public const string Table = "staff_assignment_status_changes";

    public void Configure(EntityTypeBuilder<StaffAssignmentStatusChange> builder)
    {
        var statuses = EnumColumns.SqlList<StaffAssignmentStatus>();
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_staff_assignment_status_changes_from_status", $"from_status IN ({statuses})");
            table.HasCheckConstraint("ck_staff_assignment_status_changes_to_status", $"to_status IN ({statuses})");
            table.HasCheckConstraint(
                "ck_staff_assignment_status_changes_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        builder.Property(c => c.FromStatus).HasConversion(EnumColumns.UpperSnake<StaffAssignmentStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ToStatus).HasConversion(EnumColumns.UpperSnake<StaffAssignmentStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Reason).HasMaxLength(StaffAssignmentStatusChange.ReasonMaxLength)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20);

        builder.HasIndex(c => new { c.TenantId, c.AssignmentId, c.OccurredAt });
    }
}
