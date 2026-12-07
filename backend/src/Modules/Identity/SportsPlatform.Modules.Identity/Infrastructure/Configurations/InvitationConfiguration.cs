using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.Modules.Identity.Domain.Invitations;
using SportsPlatform.Modules.Identity.Domain.Memberships;

namespace SportsPlatform.Modules.Identity.Infrastructure.Configurations;

/// <summary>
/// <c>identity.invitations</c>: tenant-owned (RLS, S03 D8). At most one pending invitation per tenant and email. The
/// token hash is unique across tenants and doesn't start with <c>tenant_id</c>: the identity directory finds an
/// invitation by it before any tenant is set (S03-T4c2).
/// </summary>
internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public const string Table = "invitations";

    /// <summary>
    /// Includes <c>status</c> although the filter fixes it: EF then sees a superseded invitation's index value change
    /// and saves that update before inserting its replacement.
    /// </summary>
    public const string PendingEmailIndex = "ux_invitations_tenant_id_normalized_email_pending";

    public const string TokenHashIndex = "ux_invitations_token_hash";

    // ADR-0015: contacts are PRIVATE (docs/architecture/data-conventions.md).
    private const string _pii = "pii";
    private const string _private = "PRIVATE";

    public void Configure(EntityTypeBuilder<Invitation> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_invitations_status", $"status IN ({EnumColumns.SqlList<InvitationStatus>()})");
            table.HasCheckConstraint("ck_invitations_token", "(token_hash IS NULL) = (token_issued_at IS NULL)");
            table.HasCheckConstraint("ck_invitations_revoked", "(status = 'REVOKED') = (revoked_by IS NOT NULL AND revoked_at IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_invitations_accepted",
                "(status = 'ACCEPTED') = (accepted_by IS NOT NULL AND accepted_at IS NOT NULL AND membership_id IS NOT NULL)");
        });

        builder.Property(i => i.Email).HasMaxLength(Invitation.EmailMaxLength).HasAnnotation(_pii, _private);
        builder.Property(i => i.NormalizedEmail).HasMaxLength(Invitation.EmailMaxLength).HasAnnotation(_pii, _private);
        builder.Property(i => i.Status).HasConversion(EnumColumns.UpperSnake<InvitationStatus>()).HasMaxLength(20);
        builder.Ignore(i => i.RoleCodes);

        // Every read of an invitation needs its roles (the owner rule, the response, the acceptance).
        builder.HasAlternateKey(i => new { i.TenantId, i.Id }).HasName("ak_invitations_tenant_id_id");
        builder.HasMany(i => i.Roles).WithOne()
            .HasForeignKey(r => new { r.TenantId, r.InvitationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(i => i.Roles).HasField("_roles").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        builder.HasIndex(i => new { i.TenantId, i.NormalizedEmail, i.Status })
            .IsUnique()
            .HasFilter("status = 'PENDING'")
            .HasDatabaseName(PendingEmailIndex);

        builder.HasIndex(i => i.TokenHash).IsUnique().HasDatabaseName(TokenHashIndex);

        // The membership the acceptance created, in the same tenant (a composite key, like role assignments').
        builder.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(i => new { i.TenantId, i.MembershipId })
            .HasPrincipalKey(m => new { m.TenantId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// <c>identity.invitation_roles</c>: tenant-owned (RLS) and append-only, each row pointing at its tenant's invitation
/// through <c>(tenant_id, invitation_id)</c>. A tenant-wide role has no scope ID; a role and scope appear once per
/// invitation (S08 D14).
/// </summary>
internal sealed class InvitationRoleConfiguration : IEntityTypeConfiguration<InvitationRole>
{
    public const string Table = "invitation_roles";

    public void Configure(EntityTypeBuilder<InvitationRole> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_invitation_roles_scope_type", $"scope_type IN ({EnumColumns.SqlList<AssignmentScope>()})");
            table.HasCheckConstraint("ck_invitation_roles_scope_id", "(scope_type = 'TENANT') = (scope_id IS NULL)");
            table.HasCheckConstraint("ck_invitation_roles_ordinal", "ordinal >= 0");
        });
        builder.IsAppendOnly();

        builder.Property(r => r.RoleCode).HasMaxLength(RoleAssignment.RoleCodeMaxLength);
        builder.Property(r => r.ScopeType).HasConversion(EnumColumns.UpperSnake<AssignmentScope>()).HasMaxLength(20);

        builder.HasIndex(r => new { r.TenantId, r.InvitationId, r.RoleCode, r.ScopeType, r.ScopeId })
            .IsUnique()
            .AreNullsDistinct(false)
            .HasDatabaseName("ux_invitation_roles_invitation_role_scope");
        builder.HasIndex(r => new { r.TenantId, r.InvitationId, r.Ordinal })
            .IsUnique()
            .HasDatabaseName("ux_invitation_roles_invitation_ordinal");
    }
}
