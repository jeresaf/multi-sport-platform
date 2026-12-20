using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;

namespace SportsPlatform.Modules.Competitions.Infrastructure.Configurations;

/// <summary>
/// <c>competition.eligibility_overrides</c> (S09 D11, T4b2): append-only (migration <c>AppendOnly</c>), tenant-owned (RLS),
/// pointing at the roster entry and the evaluation it overrode by composite tenant keys. <c>sequence</c> orders an entry's
/// overrides. All <c>INTERNAL</c> (D19).
/// </summary>
internal sealed class EligibilityOverrideConfiguration : IEntityTypeConfiguration<EligibilityOverride>
{
    public const string Table = "eligibility_overrides";

    public void Configure(EntityTypeBuilder<EligibilityOverride> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint(
                "ck_eligibility_overrides_overridden_result",
                $"overridden_result IN ('{nameof(EligibilityResult.Conditional).ToUpperInvariant()}', " +
                $"'{nameof(EligibilityResult.Ineligible).ToUpperInvariant()}')");
            table.HasCheckConstraint(
                "ck_eligibility_overrides_overridden_reasons",
                $"overridden_reasons <@ ARRAY[{EnumColumns.SqlList<EligibilityReason>()}]::character varying(30)[] " +
                "AND cardinality(overridden_reasons) > 0");
            table.HasCheckConstraint(
                "ck_eligibility_overrides_reason",
                $"char_length(btrim(reason)) BETWEEN 1 AND {EligibilityOverride.ReasonMaxLength}");
        });
        builder.IsAppendOnly();

        builder.Property(o => o.Sequence).UseIdentityByDefaultColumn();
        builder.Property(o => o.EvaluationSequence).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.OverriddenResult).HasConversion(EnumColumns.UpperSnake<EligibilityResult>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.PrimitiveCollection(o => o.OverriddenReasons).HasField("_overriddenReasons")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .HasAnnotation(Pii.Annotation, Pii.Name(PersonalDataClass.Internal))
            .ElementType(element => element.HasConversion(EnumColumns.UpperSnake<EligibilityReason>()).HasMaxLength(30));
        builder.Property(o => o.Reason).HasMaxLength(EligibilityOverride.ReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.ExpiresOn).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.OverriddenBy).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.OverriddenAt).IsPersonalData(PersonalDataClass.Internal);

        builder.HasOne<RosterEntry>().WithMany()
            .HasForeignKey(o => new { o.TenantId, o.RosterEntryId })
            .HasPrincipalKey(entry => new { entry.TenantId, entry.Id })
            .HasConstraintName("fk_eligibility_overrides_roster_entries")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EligibilityEvaluation>().WithMany()
            .HasForeignKey(o => new { o.TenantId, o.EvaluationId })
            .HasPrincipalKey(evaluation => new { evaluation.TenantId, evaluation.Id })
            .HasConstraintName("fk_eligibility_overrides_eligibility_evaluations")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(o => new { o.TenantId, o.RosterEntryId, o.Sequence });
        builder.HasIndex(o => new { o.TenantId, o.EvaluationId });
    }
}
