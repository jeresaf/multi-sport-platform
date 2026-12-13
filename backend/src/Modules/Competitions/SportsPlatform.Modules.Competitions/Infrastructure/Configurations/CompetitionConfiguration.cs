using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain;
using SportsPlatform.Modules.Competitions.Domain.Competitions;

namespace SportsPlatform.Modules.Competitions.Infrastructure.Configurations;

/// <summary>
/// <c>competition.competitions</c> (S09 D2): tenant-owned (RLS). What the public pages may show is <c>PUBLIC</c>; the
/// keys and the description are <c>INTERNAL</c> (D19). The slug is unique per tenant among every status. Two
/// competitions of one variant with the same name key can't both be out of the archive: the use cases check it under
/// <c>competition.competitions:&lt;tenantId&gt;</c>, and a partial unique index backs them up. The governing
/// organisation is Registry's and the logo a Platform asset (IDs only: other modules' schemas, AR-04). A tenant has a
/// handful of competitions: the directory's search needs no trigram index.
/// </summary>
internal sealed class CompetitionConfiguration : IEntityTypeConfiguration<Competition>
{
    public const string Table = "competitions";
    public const string SlugIndex = "ux_competitions_tenant_id_slug";
    public const string NameKeyIndex = "ux_competitions_tenant_id_variant_name_key";
    public const string DirectoryIndex = "ix_competitions_tenant_id_sort_key_id";

    public void Configure(EntityTypeBuilder<Competition> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_competitions_status", $"status IN ({EnumColumns.SqlList<CompetitionStatus>()})");
            table.HasCheckConstraint(
                "ck_competitions_slug",
                $"slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$' AND char_length(slug) BETWEEN {Slugs.MinLength} AND {Slugs.MaxLength}");
            table.HasCheckConstraint("ck_competitions_variant", "variant <> ''");
            table.HasCheckConstraint("ck_competitions_name_key", "name_key <> ''");
            table.HasCheckConstraint("ck_competitions_sort_key", "sort_key <> ''");
        });

        builder.Property(c => c.Variant).HasMaxLength(CompetitionDetails.VariantMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.Name).HasMaxLength(CompetitionDetails.NameMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.NameKey).HasMaxLength(CompetitionDetails.NameMaxLength).IsPersonalData(PersonalDataClass.Internal);

        // "C": byte order, so the directory sorts and pages the same way in every database, whatever its locale.
        builder.Property(c => c.SortKey).HasMaxLength(CompetitionDetails.NameMaxLength).UseCollation("C")
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ShortName).HasMaxLength(CompetitionDetails.ShortNameMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.Slug).HasMaxLength(Slugs.MaxLength).UseCollation("C").IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.GoverningOrganisationId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.Description).HasMaxLength(CompetitionDetails.DescriptionMaxLength)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.LogoAssetId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(c => c.Status).HasConversion(EnumColumns.UpperSnake<CompetitionStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);

        builder.HasAlternateKey(c => new { c.TenantId, c.Id }).HasName("ak_competitions_tenant_id_id");
        builder.HasMany(c => c.StatusHistory).WithOne()
            .HasForeignKey(change => new { change.TenantId, change.CompetitionId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(c => c.StatusHistory).HasField("_statusHistory").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(c => new { c.TenantId, c.Slug }).IsUnique().HasDatabaseName(SlugIndex);
        builder.HasIndex(c => new { c.TenantId, c.Variant, c.NameKey }).IsUnique()
            .HasFilter("status <> 'ARCHIVED'")
            .HasDatabaseName(NameKeyIndex);
        builder.HasIndex(c => new { c.TenantId, c.SortKey, c.Id }).HasDatabaseName(DirectoryIndex);
    }
}

/// <summary><c>competition.competition_status_changes</c> (S09 D2): append-only (migration <c>AppendOnly</c>), tenant-owned (RLS).</summary>
internal sealed class CompetitionStatusChangeConfiguration : IEntityTypeConfiguration<CompetitionStatusChange>
{
    public const string Table = "competition_status_changes";

    public void Configure(EntityTypeBuilder<CompetitionStatusChange> builder)
    {
        var statuses = EnumColumns.SqlList<CompetitionStatus>();
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_competition_status_changes_from_status", $"from_status IN ({statuses})");
            table.HasCheckConstraint("ck_competition_status_changes_to_status", $"to_status IN ({statuses})");
            table.HasCheckConstraint(
                "ck_competition_status_changes_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
        });
        builder.IsAppendOnly();

        // The status is PUBLIC; its history and reasons are INTERNAL (D19).
        builder.Property(c => c.FromStatus).HasConversion(EnumColumns.UpperSnake<CompetitionStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ToStatus).HasConversion(EnumColumns.UpperSnake<CompetitionStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Reason).HasMaxLength(CompetitionStatusChange.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20);

        builder.HasIndex(c => new { c.TenantId, c.CompetitionId, c.OccurredAt });
    }
}
