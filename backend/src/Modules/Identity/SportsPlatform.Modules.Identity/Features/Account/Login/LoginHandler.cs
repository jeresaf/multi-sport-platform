using Microsoft.AspNetCore.Identity;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Identity.Infrastructure;
using SportsPlatform.Modules.Identity.Infrastructure.Sessions;
using SportsPlatform.Modules.Identity.Infrastructure.Users;

namespace SportsPlatform.Modules.Identity.Features.Account.Login;

/// <summary>
/// Signs in with email and password (S03 D15). Unknown email, wrong password, a locked or unconfirmed account all answer
/// <c>AUTH_INVALID_CREDENTIALS</c>; the audit entry records the real reason. Five wrong passwords lock the account for
/// 15 minutes. The store doesn't save (UserStore), so the failed-attempt count is saved here, with the DENIED entry.
/// </summary>
public sealed class LoginHandler(
    IdentityDbContext context,
    UserManager<User> users,
    SignInManager<User> signIn,
    AuditScope audit,
    TimeProvider timeProvider)
{
    // Hashed in place of a check Identity skips (unknown email, locked or unconfirmed account), so every refusal takes as
    // long as a wrong password.
    private static readonly User _nobody = User.Create("nobody@invalid.example", emailConfirmed: false);

    public async Task<Result> HandleAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var password = request.Password!;

        var user = await users.FindByEmailAsync(request.Email!.Trim());
        if (user is null)
        {
            _ = users.PasswordHasher.HashPassword(_nobody, password);
            audit.Describe(AccountEndpoints.UserEntityType, metadata: new LoginFailure(LoginFailureReason.UnknownEmail));
            return Result.Failure(IdentityErrors.InvalidCredentials);
        }

        audit.Describe(AccountEndpoints.UserEntityType, user.Id);

        // Identity refuses a locked or unconfirmed account before it checks the password: hash anyway, so those answers
        // take as long as a wrong password or an unknown email.
        if (!await signIn.CanSignInAsync(user) || (users.SupportsUserLockout && await users.IsLockedOutAsync(user)))
        {
            _ = users.PasswordHasher.HashPassword(_nobody, password);
        }

        var result = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            // Saves the reset failed-attempt count (and commits the entry) before the cookie is issued. A lost race is
            // applied again rather than answered with a 409, which an unknown email could never get.
            if (!await context.SaveCurrentAsync(
                    user,
                    async () =>
                    {
                        // Wrong passwords sent at the same time locked the account first.
                        if (await users.IsLockedOutAsync(user))
                        {
                            return false;
                        }

                        _ = await users.ResetAccessFailedCountAsync(user);
                        return true;
                    },
                    cancellationToken))
            {
                // Refused like any sign-in, on purpose; a 409 would tell the caller
                // the account exists. The user tries again.
                return Result.Failure(IdentityErrors.InvalidCredentials);
            }

            await signIn.SignInAsync(user, SessionCookie.NewSession(timeProvider.GetUtcNow()), authenticationMethod: null);
            return Result.Success();
        }

        var reason = result.IsLockedOut ? LoginFailureReason.LockedOut
            : result.IsNotAllowed ? LoginFailureReason.NotAllowed
            : LoginFailureReason.WrongPassword;
        audit.Describe(metadata: new LoginFailure(reason));
        audit.RecordOnSave(AuditOutcome.Denied, IdentityErrors.InvalidCredentials);
        // A save that still fails leaves the entry to the audit middleware (DENIED, from the 401).
        _ = await context.SaveCurrentAsync(
            user,
            async () =>
            {
                if (reason == LoginFailureReason.WrongPassword && !await users.IsLockedOutAsync(user))
                {
                    _ = await users.AccessFailedAsync(user);
                }

                return true;
            },
            cancellationToken);
        return Result.Failure(IdentityErrors.InvalidCredentials);
    }
}
