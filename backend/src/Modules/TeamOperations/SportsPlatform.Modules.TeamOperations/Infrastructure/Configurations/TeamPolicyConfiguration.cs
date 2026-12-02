using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.TeamPolicies;

namespace SportsPlatform.Modules.TeamOperations.Infrastructure.Configurations;

/// <summary>
/// <c>teamops.team_policies</c> (S08 D11): tenant-owned (RLS), one row per tenant (<see cref="TenantIndex"/>), absent
/// until the first change. <c>INTERNAL</c> (D18).
/// </summary>
internal sealed class TeamPolicyConfiguration : IEntityTypeConfiguration<TeamPolicy>
{
    public const string Table = "team_policies";
    public const string TenantIndex = "ux_team_policies_tenant_id";

    public void Configure(EntityTypeBuilder<TeamPolicy> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint(
                "ck_team_policies_membership_concurrency",
                $"membership_concurrency IN ({EnumColumns.SqlList<MembershipConcurrency>()})");
            table.HasCheckConstraint(
                "ck_team_policies_shirt_number_clash", $"shirt_number_clash IN ({EnumColumns.SqlList<ShirtNumberClash>()})");
        });

        builder.Property(p => p.MembershipConcurrency).HasConversion(EnumColumns.UpperSnake<MembershipConcurrency>())
            .HasMaxLength(20).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(p => p.ShirtNumberClash).HasConversion(EnumColumns.UpperSnake<ShirtNumberClash>())
            .HasMaxLength(20).IsPersonalData(PersonalDataClass.Internal);

        builder.HasIndex(p => p.TenantId).IsUnique().HasDatabaseName(TenantIndex);
    }
}
