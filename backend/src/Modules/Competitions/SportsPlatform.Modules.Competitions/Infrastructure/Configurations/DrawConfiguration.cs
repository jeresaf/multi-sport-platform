using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;

namespace SportsPlatform.Modules.Competitions.Infrastructure.Configurations;

/// <summary>
/// <c>competition.draws</c> (S09 D13): append-only (migration <c>AppendOnly</c>), tenant-owned (RLS), each the child of an
/// edition by the composite tenant key. <c>sequence</c> (an identity column) orders an edition's draws. The seed (a
/// 64-bit unsigned number) is <c>numeric(20,0)</c>; the entrants are a <c>uuid[]</c> in the order drawn (a null is a bye).
/// Seeds, inputs and reasons are <c>INTERNAL</c> (D19); the structure the draw made is the published one's once published.
/// </summary>
internal sealed class DrawConfiguration : IEntityTypeConfiguration<Draw>
{
    public const string Table = "draws";

    public void Configure(EntityTypeBuilder<Draw> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_draws_kind", $"kind IN ({EnumColumns.SqlList<DrawKind>()})");
            table.HasCheckConstraint("ck_draws_versions", "format_version >= 1 AND rules_template_version >= 1");
            table.HasCheckConstraint("ck_draws_output_hash", "output_hash ~ '^sha256:[0-9a-f]{64}$'");
            table.HasCheckConstraint(
                "ck_draws_parameters", "jsonb_typeof(parameters) = 'object' AND jsonb_typeof(rules_parameters) = 'object'");
            table.HasCheckConstraint(
                "ck_draws_reason",
                $"(kind = 'OVERRIDE') = (reason IS NOT NULL) AND (reason IS NULL OR char_length(btrim(reason)) BETWEEN 1 AND {Draw.ReasonMaxLength})");
        });
        builder.IsAppendOnly();
        builder.HasAlternateKey(d => new { d.TenantId, d.Id }).HasName("ak_draws_tenant_id_id");

        builder.Property(d => d.Sequence).UseIdentityByDefaultColumn();
        builder.Property(d => d.Kind).HasConversion(EnumColumns.UpperSnake<DrawKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.Seeding).HasMaxLength(Draw.CodeMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.PrimitiveCollection(d => d.Entrants).HasField("_entrants")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .HasAnnotation(Pii.Annotation, Pii.Name(PersonalDataClass.Internal));
        builder.Property(d => d.ParametersJson).HasColumnName("parameters").HasColumnType("jsonb")
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.Seed).HasColumnType("numeric(20,0)").IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.FormatCode).HasMaxLength(Draw.CodeMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.FormatVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.RulesTemplateCode).HasMaxLength(Draw.CodeMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.RulesTemplateVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.RulesParametersJson).HasColumnName("rules_parameters").HasColumnType("jsonb")
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.OutputHash).HasMaxLength(EditionRules.HashMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.Reason).HasMaxLength(Draw.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.DrawnBy).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(d => d.DrawnAt).IsPersonalData(PersonalDataClass.Internal);
        builder.Ignore(d => d.Parameters);
        builder.Ignore(d => d.RulesParameters);

        builder.HasOne<Edition>().WithMany()
            .HasForeignKey(d => new { d.TenantId, d.EditionId })
            .HasPrincipalKey(e => new { e.TenantId, e.Id })
            .HasConstraintName("fk_draws_editions")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(d => d.Stages).WithOne()
            .HasForeignKey(stage => new { stage.TenantId, stage.DrawId })
            .HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(d => d.Stages).HasField("_stages").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(d => new { d.TenantId, d.EditionId, d.Sequence });
    }
}

/// <summary><c>competition.stages</c> (S09 D13): append-only, tenant-owned (RLS), each the child of a draw.</summary>
internal sealed class StageConfiguration : IEntityTypeConfiguration<Stage>
{
    public const string Table = "stages";

    public void Configure(EntityTypeBuilder<Stage> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_stages_type", $"type IN ({EnumColumns.SqlList<StageType>()})");
            table.HasCheckConstraint("ck_stages_position", "position >= 1");
        });
        builder.IsAppendOnly();
        builder.HasAlternateKey(s => new { s.TenantId, s.Id }).HasName("ak_stages_tenant_id_id");

        // The structure is PUBLIC once published (D19).
        builder.Property(s => s.Position).IsPersonalData(PersonalDataClass.Public);
        builder.Property(s => s.Code).HasMaxLength(Draw.CodeMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(s => s.Type).HasConversion(EnumColumns.UpperSnake<StageType>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);

        builder.HasMany(s => s.Rounds).WithOne()
            .HasForeignKey(round => new { round.TenantId, round.StageId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(s => s.Rounds).HasField("_rounds").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(s => new { s.TenantId, s.DrawId, s.Position }).IsUnique();
    }
}

/// <summary><c>competition.rounds</c> (S09 D13): append-only, tenant-owned (RLS), each the child of a stage.</summary>
internal sealed class RoundConfiguration : IEntityTypeConfiguration<Round>
{
    public const string Table = "rounds";

    public void Configure(EntityTypeBuilder<Round> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_rounds_number", "number >= 1");
            table.HasCheckConstraint("ck_rounds_bracket_places", "bracket_places IS NULL OR bracket_places >= 2");
        });
        builder.IsAppendOnly();
        builder.HasAlternateKey(r => new { r.TenantId, r.Id }).HasName("ak_rounds_tenant_id_id");

        builder.Property(r => r.Number).IsPersonalData(PersonalDataClass.Public);
        builder.Property(r => r.Code).HasMaxLength(Draw.CodeMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(r => r.BracketPlaces).IsPersonalData(PersonalDataClass.Public);

        builder.HasMany(r => r.Pairings).WithOne()
            .HasForeignKey(pairing => new { pairing.TenantId, pairing.RoundId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(r => r.Pairings).HasField("_pairings").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(r => new { r.TenantId, r.StageId, r.Number }).IsUnique();
    }
}

/// <summary>
/// <c>competition.pairings</c> (S09 D13): append-only, tenant-owned (RLS), each the child of a round. A side is an entrant
/// (its registration ID, no foreign key: the registration is the draw's input, checked when drawn), the winner or loser of
/// an earlier pairing (its code), or a bye (neither); a check keeps each side to its kind.
/// </summary>
internal sealed class PairingConfiguration : IEntityTypeConfiguration<Pairing>
{
    public const string Table = "pairings";

    private static readonly string[] _sides = ["home", "away"];

    public void Configure(EntityTypeBuilder<Pairing> builder)
    {
        var kinds = EnumColumns.SqlList<PairingSideKind>();
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_pairings_number", "number >= 1");
            foreach (var side in _sides)
            {
                table.HasCheckConstraint($"ck_pairings_{side}_kind", $"{side}_kind IN ({kinds})");
                table.HasCheckConstraint(
                    $"ck_pairings_{side}_side",
                    $"({side}_kind = 'ENTRANT' AND {side}_registration_id IS NOT NULL AND {side}_reference IS NULL) " +
                    $"OR ({side}_kind IN ('WINNER_OF', 'LOSER_OF') AND {side}_registration_id IS NULL AND {side}_reference IS NOT NULL) " +
                    $"OR ({side}_kind = 'BYE' AND {side}_registration_id IS NULL AND {side}_reference IS NULL)");
            }
        });
        builder.IsAppendOnly();

        builder.Property(p => p.Number).IsPersonalData(PersonalDataClass.Public);
        builder.Property(p => p.Code).HasMaxLength(Draw.CodeMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(p => p.HomeKind).HasConversion(EnumColumns.UpperSnake<PairingSideKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);
        builder.Property(p => p.HomeRegistrationId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(p => p.HomeReference).HasMaxLength(Draw.CodeMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Property(p => p.AwayKind).HasConversion(EnumColumns.UpperSnake<PairingSideKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Public);
        builder.Property(p => p.AwayRegistrationId).IsPersonalData(PersonalDataClass.Public);
        builder.Property(p => p.AwayReference).HasMaxLength(Draw.CodeMaxLength).IsPersonalData(PersonalDataClass.Public);
        builder.Ignore(p => p.IsBye);

        builder.HasIndex(p => new { p.TenantId, p.RoundId, p.Number }).IsUnique();

        // A side names a registration of the same tenant (multi-tenancy.md: composite keys onto the parent).
        builder.HasOne<Registration>().WithMany()
            .HasForeignKey(p => new { p.TenantId, p.HomeRegistrationId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id })
            .HasConstraintName("fk_pairings_registrations_home")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Registration>().WithMany()
            .HasForeignKey(p => new { p.TenantId, p.AwayRegistrationId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id })
            .HasConstraintName("fk_pairings_registrations_away")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// <c>competition.structure_status_changes</c> (S09 D13; owner, S09-T5b plan): append-only (migration <c>AppendOnly</c>),
/// tenant-owned (RLS), each the child of an edition and naming a draw of the same tenant, both by composite keys.
/// <c>sequence</c> (an identity column) orders an edition's rows. Everything is <c>INTERNAL</c> (D19).
/// </summary>
internal sealed class StructureStatusChangeConfiguration : IEntityTypeConfiguration<StructureStatusChange>
{
    public const string Table = "structure_status_changes";

    public void Configure(EntityTypeBuilder<StructureStatusChange> builder)
    {
        var statuses = EnumColumns.SqlList<StructureStatus>();
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_structure_status_changes_from_status", $"from_status IN ({statuses})");
            table.HasCheckConstraint("ck_structure_status_changes_to_status", $"to_status IN ({statuses})");
            table.HasCheckConstraint(
                "ck_structure_status_changes_actor_kind", $"actor_kind IN ({EnumColumns.SqlList<ActorKind>()})");
            table.HasCheckConstraint(
                "ck_structure_status_changes_reason",
                "(from_status = 'PUBLISHED' AND to_status = 'DRAFT') = (reason IS NOT NULL) " +
                $"AND (reason IS NULL OR char_length(btrim(reason)) BETWEEN 1 AND {StructureStatusChange.ReasonMaxLength})");
        });
        builder.IsAppendOnly();

        builder.Property(c => c.Sequence).UseIdentityByDefaultColumn();
        builder.Property(c => c.DrawId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.FromStatus).HasConversion(EnumColumns.UpperSnake<StructureStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ToStatus).HasConversion(EnumColumns.UpperSnake<StructureStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.Reason).HasMaxLength(StructureStatusChange.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(c => c.ActorKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20);

        builder.HasOne<Draw>().WithMany()
            .HasForeignKey(c => new { c.TenantId, c.DrawId })
            .HasPrincipalKey(d => new { d.TenantId, d.Id })
            .HasConstraintName("fk_structure_status_changes_draws")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(c => new { c.TenantId, c.EditionId, c.Sequence });
    }
}
