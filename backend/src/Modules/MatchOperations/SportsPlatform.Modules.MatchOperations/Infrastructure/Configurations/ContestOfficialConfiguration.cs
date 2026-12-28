using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Configurations;

/// <summary>
/// <c>operations.contest_officials</c> (S11 D4): tenant-owned (RLS), <c>INTERNAL</c> (D20). A person has at most one open
/// assignment at a contest (<see cref="OpenIndex"/>).
/// </summary>
internal sealed class ContestOfficialConfiguration : IEntityTypeConfiguration<ContestOfficial>
{
    public const string Table = "contest_officials";
    public const string OpenIndex = "ux_contest_officials_open";

    public void Configure(EntityTypeBuilder<ContestOfficial> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_contest_officials_status", $"status IN ({EnumColumns.SqlList<OfficialAssignmentStatus>()})");
            table.HasCheckConstraint("ck_contest_officials_assigned_by_kind", $"assigned_by_kind IN ({EnumColumns.SqlList<ActorKind>()})");
            table.HasCheckConstraint("ck_contest_officials_removed_by_kind", $"removed_by_kind IN ({EnumColumns.SqlList<ActorKind>()})");
            table.HasCheckConstraint(
                "ck_contest_officials_removal",
                "num_nulls(removed_by_kind, removed_by_id, removed_at, removal_reason) = CASE status WHEN 'REMOVED' THEN 0 ELSE 4 END");
        });

        builder.Property(o => o.PersonId).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.Role).HasMaxLength(Contest.CodeMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.Status).HasConversion(EnumColumns.UpperSnake<OfficialAssignmentStatus>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.Grade).HasMaxLength(ContestOfficial.GradeMaxLength).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.LicenceValidUntil).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.AssignedByKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.AssignedById).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.AssignedAt).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.RemovedByKind).HasConversion(EnumColumns.UpperSnake<ActorKind>()).HasMaxLength(20)
            .IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.RemovedById).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.RemovedAt).IsPersonalData(PersonalDataClass.Internal);
        builder.Property(o => o.RemovalReason).HasMaxLength(ContestOfficial.RemovalReasonMaxLength).IsPersonalData(PersonalDataClass.Internal);

        // Only a published contest has officials, and those are never deleted.
        builder.HasOne<Contest>().WithMany()
            .HasForeignKey(o => new { o.TenantId, o.ContestId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .HasConstraintName("fk_contest_officials_contests")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(o => new { o.TenantId, o.ContestId });

        // Led by the person, so it also finds their other contests (D5).
        builder.HasIndex(o => new { o.TenantId, o.PersonId, o.ContestId }).IsUnique().HasFilter("status = 'ASSIGNED'").HasDatabaseName(OpenIndex);
    }
}
