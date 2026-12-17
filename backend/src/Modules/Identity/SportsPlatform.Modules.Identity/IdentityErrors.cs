using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.Identity;

/// <summary>The Identity module's expected failures; exported to docs/generated/errors.md by the CLI.</summary>
public static class IdentityErrors
{
    /// <summary>
    /// Sign-in refused (S03 D15): an unknown email, a wrong password, a locked or unconfirmed account all answer this,
    /// so the answer never tells whether an account exists. The audit entry records the real reason.
    /// </summary>
    public static readonly Error InvalidCredentials = new(
        "AUTH_INVALID_CREDENTIALS", "The email or password is incorrect, or the account can't sign in right now.", ErrorKind.Unauthorized);

    public static readonly Error ConcurrencyConflict = new(
        "AUTH_CONCURRENCY_CONFLICT", "The account or membership was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    /// <summary>
    /// The password fails the policy (S03 D15: at least 12 characters, no composition rules). On the account endpoints,
    /// <c>errors</c> names the field and <c>detail</c> the rule.
    /// </summary>
    public static readonly Error PasswordRejected = new(
        "AUTH_PASSWORD_REJECTED", "The password was rejected: use at least 12 characters.", ErrorKind.Validation);

    /// <summary>
    /// Password change with a wrong current password. A 400, not a 401: the session is fine, and a 401 would read as a
    /// lost one. Counts toward the lockout like a wrong password at sign-in.
    /// </summary>
    public static readonly Error CurrentPasswordInvalid = new(
        "AUTH_CURRENT_PASSWORD_INVALID", "The current password is incorrect.", ErrorKind.Validation);

    /// <summary>A reset token that is malformed, unknown, expired, already used or replaced by a newer one.</summary>
    public static readonly Error ResetTokenInvalid = new(
        "AUTH_RESET_TOKEN_INVALID", "The reset link is invalid or has expired. Ask for a new one.", ErrorKind.Validation);

    /// <summary>
    /// Too many sign-in or password-reset requests from this address or for this email (S03 D15). <c>Retry-After</c>
    /// says when to try again.
    /// </summary>
    public static readonly Error RateLimited = new(
        "AUTH_RATE_LIMITED", "Too many attempts. Wait a while and try again.", ErrorKind.TooManyRequests);

    /// <summary>Creating a user whose email another user has (CLI <c>create-platform-admin</c>).</summary>
    public static readonly Error UserExists = new(
        "AUTH_USER_EXISTS", "A user with this email already exists.", ErrorKind.Conflict);

    /// <summary>
    /// A membership change its status doesn't allow (docs/domain/state-machines.md, "Tenant membership"), such as
    /// restoring an active member, or any change to a removed one.
    /// </summary>
    public static readonly Error MembershipTransitionInvalid = new(
        "AUTH_MEMBERSHIP_TRANSITION_INVALID", "The membership's status doesn't allow this change.", ErrorKind.Conflict);

    /// <summary>
    /// The role can't be held there: not a tenant role, not assignable at that scope (authorization.md, "typical
    /// scope"), or a scope without its resource.
    /// </summary>
    public static readonly Error RoleNotAssignable = new(
        "AUTH_ROLE_NOT_ASSIGNABLE", "This role can't be assigned at this scope.", ErrorKind.Validation);

    /// <summary>
    /// The scope's resource can't take a role (S08 D14, S09 D17): no team or competition with this ID in the tenant, or an
    /// archived one. A scope type no module provides yet (contests) has none (owner, S08-T3a). Answered on <c>scopeId</c>.
    /// </summary>
    public static readonly Error ScopeNotFound = new(
        "AUTH_SCOPE_NOT_FOUND", "There is no such team, competition or contest in this tenant to assign the role at.", ErrorKind.Unprocessable);

    public static readonly Error RoleAlreadyAssigned = new(
        "AUTH_ROLE_ALREADY_ASSIGNED", "The member already holds this role at this scope.", ErrorKind.Conflict);

    /// <summary>No active role assignment with this ID on the membership (unknown or already revoked).</summary>
    public static readonly Error RoleAssignmentNotFound = new(
        "AUTH_ROLE_ASSIGNMENT_NOT_FOUND", "The role assignment was not found.", ErrorKind.NotFound);

    public static readonly Error MembershipNotFound = new(
        "AUTH_MEMBERSHIP_NOT_FOUND", "No such member in this tenant.", ErrorKind.NotFound);

    /// <summary>
    /// The change would leave the tenant without an active <c>TENANT_OWNER</c> (S03 D17): suspending, removing or
    /// revoking the owner role of its only active owner. Ownership transfer is out of scope: grant a second owner first.
    /// </summary>
    public static readonly Error LastOwner = new(
        "AUTH_LAST_OWNER", "The tenant must keep at least one active owner. Make another member an owner first.", ErrorKind.Conflict);

    /// <summary>
    /// Only a <c>TENANT_OWNER</c> grants or revokes <c>TENANT_OWNER</c>, or suspends, restores or removes an owner (owner,
    /// S03-T4); a <c>TENANT_ADMIN</c> gets this.
    /// </summary>
    public static readonly Error OwnerRequired = new(
        "AUTH_OWNER_REQUIRED", "Only a tenant owner can change an owner or the owner role.", ErrorKind.Forbidden);

    /// <summary>No invitation with this ID in this tenant.</summary>
    public static readonly Error InvitationNotFound = new(
        "AUTH_INVITATION_NOT_FOUND", "No such invitation in this tenant.", ErrorKind.NotFound);

    /// <summary>
    /// A change the invitation's state doesn't allow (docs/domain/state-machines.md, "Invitation"): revoking one that is
    /// accepted, revoked or expired.
    /// </summary>
    public static readonly Error InvitationTransitionInvalid = new(
        "AUTH_INVITATION_TRANSITION_INVALID", "The invitation is no longer pending.", ErrorKind.Conflict);

    /// <summary>
    /// Inviting an email whose user already has a membership of the tenant that is not removed (active or suspended):
    /// give them roles or restore them instead.
    /// </summary>
    public static readonly Error AlreadyMember = new(
        "AUTH_ALREADY_MEMBER", "This person is already a member of the tenant.", ErrorKind.Conflict);

    /// <summary>
    /// No one is invited into, or joins, an <c>ARCHIVED</c> tenant: the platform console's owner invitation (owner,
    /// S03-T4c1) and accepting an invitation (T4c2) refuse it. Other statuses are allowed, so a suspended tenant can get
    /// a new owner.
    /// </summary>
    public static readonly Error TenantArchived = new(
        "AUTH_TENANT_ARCHIVED", "The tenant is archived: no one can be invited to it or join it until it is unarchived.", ErrorKind.Conflict);

    /// <summary>
    /// An invitation token that is malformed, unknown, revoked or replaced by a newer invitation or email (S03-T4c2):
    /// these answer alike, so a revoked link tells nothing about the invitation.
    /// </summary>
    public static readonly Error InvitationTokenInvalid = new(
        "AUTH_INVITATION_TOKEN_INVALID", "The invitation link is invalid or no longer works. Ask for a new invitation.", ErrorKind.NotFound);

    /// <summary>The invitation was still pending when its 7 days ran out (<c>EXPIRED</c>, final): ask for a new one.</summary>
    public static readonly Error InvitationExpired = new(
        "AUTH_INVITATION_EXPIRED", "The invitation has expired. Ask for a new invitation.", ErrorKind.Gone);

    /// <summary>The invitation was accepted already (a token works once): sign in instead.</summary>
    public static readonly Error InvitationAlreadyAccepted = new(
        "AUTH_INVITATION_ALREADY_ACCEPTED", "The invitation has been accepted already. Sign in instead.", ErrorKind.Conflict);

    /// <summary>
    /// The invited email has an account, and the caller isn't signed in as it (anonymous or another user): sign in as
    /// that user, then accept. A 403, not a 401, so a client doesn't take it for a lost session.
    /// </summary>
    public static readonly Error InvitationSignInRequired = new(
        "AUTH_INVITATION_SIGN_IN_REQUIRED", "The invited email has an account: sign in with it to accept the invitation.", ErrorKind.Forbidden);
}
