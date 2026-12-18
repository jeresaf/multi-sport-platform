using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;

namespace SportsPlatform.Modules.Competitions.Infrastructure.Configurations;

/// <summary>
/// <c>competition.editions</c> (S09 D3, D5): tenant-owned (RLS), each the child of a competition by a composite key. The
/// label, slug, dates and status are <c>PUBLIC</c> (D19); the keys, entry mode and rules are <c>INTERNAL</c>. The slug is
/// unique per competition among every status; two editions of a competition that aren't cancelled can't share a label
/// key: the use cases check it under <c>competition.editions:&lt;tenantId&gt;</c>, and a partial unique index backs them
/// up. The draft snapshot is <c>text</c>, not <c>jsonb</c>, so its bytes stay as the resolver wrote them; the format's
/// parameters and the overrides are <c>jsonb</c> objects.
/// </summary>
internal sealed class EditionConfiguration : IEntityTypeConfiguration<Edition>
{
    public const string Table = "editions";
    public const string SlugIndex = "ux_editions_tenant_id_competition_id_slug";
    public const string LabelKeyIndex = "ux_editions_tenant_id_competition_id_label_key";

    public void Configure(EntityTypeBuilder<Edition> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_editions_status", $"status IN ({EnumColumns.SqlList<EditionStatus>()})");
            table.HasCheckConstraint("ck_editions_entry_mode", $"entry_mode IN ({EnumColumns.SqlList<EditionEntryMode>()})");
            table.HasCheckConstraint(
                "ck_editions_slug",
                $"slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$' AND char_length(slug) BETWEEN {Slugs.MinLength} AND {Slugs.MaxLength}");
            table.HasCheckConstraint("ck_editions_label_key", "label_key <> ''");
            table.HasCheckConstraint("ck_editions_dates", "end_date >= start_date");
            table.HasCheckConstraint(
                "ck_editions_registration_days",
                "(registration_opens_on IS NULL OR registration_opens_on <= end_date) " +
                "AND (registration_closes_on IS NULL OR registration_closes_on <= end_date) " +
                "AND (registration_opens_on IS NULL OR registration_closes_on IS NULL OR registration_opens_on <= registration_closes_on)");
            table.HasCheckConstraint(
                "ck_editions_rules_versions", "rules_template_version >= 1 AND rules_format_version >= 1");
            table.HasCheckConstraint("ck_editions_rules_hash", "rules_hash ~ '^sha256:[0-9a-f]{64}$'");
            table.HasCheckConstraint(
                "ck_editions_rules_inputs",
                "jsonb_typeof(rules_parameters) = 'object' AND jsonb_typeof(rules_overrides) = 'object'");
        });

        builder.Property(e => e.Label).HasMaxLength(EditionDetails.LabelMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(e => e.LabelKey).HasMaxLength(EditionDetails.LabelMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.Slug).HasMaxLength(Slugs.MaxLength).UseCollation("C").IsPersonalData(PersonalDataClass.Public);
        builder.Property(e => e.StartDate).IsPersonalData(PersonalDataClass.Public);
        builder.Property(e => e.EndDate).IsPersonalData(PersonalDataClass.Public);
        builder.Property(e => e.RegistrationOpensOn).IsPersonalData(PersonalDataClass.Public);
        builder.Property(e => e.RegistrationClosesOn).IsPersonalData(PersonalDataClass.Public);
        builder.Property(e => e.EntryMode).HasConversion(EnumColumns.UpperSnake<EditionEntryMode>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.Status).HasConversion(EnumColumns.UpperSnake<EditionStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);
        builder.Property(e => e.RulesTemplateCode).HasMaxLength(EditionRules.CodeMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.RulesTemplateVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.RulesFormatCode).HasMaxLength(EditionRules.CodeMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.RulesFormatVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.RulesParametersJson).HasColumnName("rules_parameters").HasColumnType("jsonb")
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.RulesOverridesJson).HasColumnName("rules_overrides").HasColumnType("jsonb")
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.RulesCanonicalJson).HasColumnName("rules_canonical_json").HasColumnType("text")
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.RulesHash).HasMaxLength(EditionRules.HashMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Ignore(e => e.Rules);

        builder.HasAlternateKey(e => new { e.TenantId, e.Id }).HasName("ak_editions_tenant_id_id");
        builder.HasOne<Competition>().WithMany()
            .HasForeignKey(e => new { e.TenantId, e.CompetitionId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(e => e.StatusHistory).WithOne()
            .HasForeignKey(change => new { change.TenantId, change.EditionId })
            .HasPrincipalKey(e => new { e.TenantId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(e => e.StatusHistory).HasField("_statusHistory").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(e => new { e.TenantId, e.CompetitionId, e.Slug }).IsUnique().HasDatabaseName(SlugIndex);
        builder.HasIndex(e => new { e.TenantId, e.CompetitionId, e.LabelKey }).IsUnique()
            .HasFilter("status <> 'CANCELLED'")
            .HasDatabaseName(LabelKeyIndex);
        builder.HasIndex(e => new { e.TenantId, e.Status });
    }
}

/// <summary><c>competition.edition_status_changes</c> (S09 D1, D4): append-only (migration <c>AppendOnly</c>), tenant-owned (RLS).</summary>
internal sealed class EditionStatusChangeConfiguration : IEntityTypeConfiguration<EditionStatusChange>
{
    public const string Table = "edition_status_changes";

    public void Configure(EntityTypeBuilder<EditionStatusChange> builder)
    {
        var statuses = EnumColumns.SqlList<EditionStatus>();
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_edition_status_changes_from_status", $"from_status IN ({statuses})");
            table.HasCheckConstraint("ck_edition_status_changes_to_status", $"to_status IN ({statuses})");
            table.HasCheckConstraint("ck_edition_status_changes_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        // The status is PUBLIC; its history and reasons are INTERNAL (D19).
        builder.Property(c => c.FromStatus).HasConversion(EnumColumns.UpperSnake<EditionStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ToStatus).HasConversion(EnumColumns.UpperSnake<EditionStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Reason).HasMaxLength(EditionStatusChange.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20);

        builder.HasIndex(c => new { c.TenantId, c.EditionId, c.OccurredAt });
    }
}
