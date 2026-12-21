using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;

namespace SportsPlatform.Modules.Competitions.Infrastructure.Configurations;

/// <summary>
/// <c>competition.eligibility_evaluations</c> (S09 D11): append-only (migration <c>AppendOnly</c>), tenant-owned (RLS),
/// each pointing at a roster entry by the composite tenant key. <c>sequence</c> is an identity column that orders an entry's
/// evaluations. Results and reasons are <c>INTERNAL</c> (D19): never on public pages.
/// </summary>
internal sealed class EligibilityEvaluationConfiguration : IEntityTypeConfiguration<EligibilityEvaluation>
{
    public const string Table = "eligibility_evaluations";

    public void Configure(EntityTypeBuilder<EligibilityEvaluation> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_eligibility_evaluations_result", $"result IN ({EnumColumns.SqlList<EligibilityResult>()})");
            table.HasCheckConstraint(
                "ck_eligibility_evaluations_reasons",
                $"reasons <@ ARRAY[{EnumColumns.SqlList<EligibilityReason>()}]::character varying(30)[] " +
                "AND (result = 'ELIGIBLE') = (cardinality(reasons) = 0)");
            table.HasCheckConstraint(
                "ck_eligibility_evaluations_consent_requirement",
                $"consent_requirement IN ({EnumColumns.SqlList<ConsentRequirement>()})");
        });
        builder.IsAppendOnly();
        builder.HasAlternateKey(e => new { e.TenantId, e.Id }).HasName("ak_eligibility_evaluations_tenant_id_id");

        builder.Property(e => e.Sequence).UseIdentityByDefaultColumn();
        builder.Property(e => e.Result).HasConversion(EnumColumns.UpperSnake<EligibilityResult>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.PrimitiveCollection(e => e.Reasons).HasField("_reasons")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .HasAnnotation(Pii.Annotation, Pii.Name(PersonalDataClass.Internal))
            .ElementType(element => element.HasConversion(EnumColumns.UpperSnake<EligibilityReason>()).HasMaxLength(30));
        builder.Property(e => e.ConsentRequirement).HasConversion(EnumColumns.UpperSnake<ConsentRequirement>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.RulesVersion).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.EvaluatedOn).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(e => e.EvaluatedAt).IsPersonalData(PersonalDataClass.Internal);

        builder.HasOne<RosterEntry>().WithMany()
            .HasForeignKey(e => new { e.TenantId, e.RosterEntryId })
            .HasPrincipalKey(entry => new { entry.TenantId, entry.Id })
            .HasConstraintName("fk_eligibility_evaluations_roster_entries")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.TenantId, e.RosterEntryId, e.Sequence });
    }
}
