using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;

namespace SportsPlatform.Modules.Competitions.Infrastructure.Configurations;

/// <summary>
/// <c>competition.registrations</c> (S09 D8): tenant-owned (RLS), each the child of an edition by a composite key; the
/// team is Registry's (no foreign key). One registration per team and edition holds a place (any status but
/// <c>WITHDRAWN</c> and <c>REJECTED</c>): the use cases check it under <c>competition.registrations:&lt;tenantId&gt;</c>,
/// and a partial unique index backs them up. The team and the status are <c>PUBLIC</c> as an entrant (D19); the source,
/// note, dates and reason are <c>INTERNAL</c>.
/// </summary>
internal sealed class RegistrationConfiguration : IEntityTypeConfiguration<Registration>
{
    public const string Table = "registrations";
    public const string PlaceIndex = "ux_registrations_tenant_id_edition_id_team_id_place";

    public void Configure(EntityTypeBuilder<Registration> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_registrations_status", $"status IN ({EnumColumns.SqlList<RegistrationStatus>()})");
            table.HasCheckConstraint("ck_registrations_source", $"source IN ({EnumColumns.SqlList<RegistrationSource>()})");
            table.HasCheckConstraint(
                "ck_registrations_reason",
                "(status IN ('REJECTED', 'DISQUALIFIED')) = (decision_reason IS NOT NULL)");
            table.HasCheckConstraint("ck_registrations_note", "note IS NULL OR btrim(note) <> ''");
        });

        builder.Property(r => r.TeamId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(r => r.Status).HasConversion(EnumColumns.UpperSnake<RegistrationStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);
        builder.Property(r => r.Source).HasConversion(EnumColumns.UpperSnake<RegistrationSource>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.SubmittedAt).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.DecidedAt).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.DecisionReason).HasMaxLength(Registration.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(r => r.Note).HasMaxLength(Registration.NoteMaxLength).IsPersonalData(PersonalDataClass.Internal);

        builder.HasAlternateKey(r => new { r.TenantId, r.Id }).HasName("ak_registrations_tenant_id_id");
        builder.HasOne<Edition>().WithMany()
            .HasForeignKey(r => new { r.TenantId, r.EditionId })
            .HasPrincipalKey(e => new { e.TenantId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(r => r.StatusHistory).WithOne()
            .HasForeignKey(change => new { change.TenantId, change.RegistrationId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(r => r.StatusHistory).HasField("_statusHistory").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(r => new { r.TenantId, r.EditionId, r.TeamId }).IsUnique()
            .HasFilter("status NOT IN ('WITHDRAWN', 'REJECTED')")
            .HasDatabaseName(PlaceIndex);
        builder.HasIndex(r => new { r.TenantId, r.EditionId, r.Status });
        builder.HasIndex(r => new { r.TenantId, r.TeamId });
    }
}

/// <summary><c>competition.registration_status_changes</c> (S09 D8): append-only (migration <c>AppendOnly</c>), tenant-owned (RLS).</summary>
internal sealed class RegistrationStatusChangeConfiguration : IEntityTypeConfiguration<RegistrationStatusChange>
{
    public const string Table = "registration_status_changes";

    public void Configure(EntityTypeBuilder<RegistrationStatusChange> builder)
    {
        var statuses = EnumColumns.SqlList<RegistrationStatus>();
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_registration_status_changes_from_status", $"from_status IN ({statuses})");
            table.HasCheckConstraint("ck_registration_status_changes_to_status", $"to_status IN ({statuses})");
            table.HasCheckConstraint(
                "ck_registration_status_changes_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        // The history and reasons are INTERNAL (D19).
        builder.Property(c => c.FromStatus).HasConversion(EnumColumns.UpperSnake<RegistrationStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ToStatus).HasConversion(EnumColumns.UpperSnake<RegistrationStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Reason).HasMaxLength(RegistrationStatusChange.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20);

        builder.HasIndex(c => new { c.TenantId, c.RegistrationId, c.OccurredAt });
    }
}
