using Microsoft.EntityFrameworkCore;

namespace SportsPlatform.Modules.Identity.Infrastructure.Users;

/// <summary>Saves of a user that must not be lost to another request that changed the same user first.</summary>
internal static class UserSaves
{
    /// <summary>
    /// Saves; when another request changed the user first, locks the user's row, reads it again, applies
    /// <paramref name="reapply"/> to it and saves. Holding the row, the second save can't lose, however many requests there
    /// are, so every wrong password counts. False when the save failed otherwise, or <paramref name="reapply"/> returned
    /// false for the current row.
    /// </summary>
    public static async Task<bool> SaveCurrentAsync(
        this IdentityDbContext context, User user, Func<Task<bool>> reapply, CancellationToken cancellationToken)
    {
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsSuccess)
        {
            return true;
        }

        if (saved.Error != IdentityErrors.ConcurrencyConflict)
        {
            return false;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync($"SELECT 1 FROM identity.users WHERE id = {user.Id} FOR UPDATE", cancellationToken);
        await context.Entry(user).ReloadAsync(cancellationToken);
        if (!await reapply() || (await context.SaveChangesResultAsync(cancellationToken)).IsFailure)
        {
            return false;
        }

        await transaction.CommitAsync(CancellationToken.None);
        return true;
    }
}
