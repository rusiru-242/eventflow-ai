using System.Security.Cryptography;
using EventFlow.Domain.Access;
using EventFlow.Infrastructure.Identity;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Auth;

/// <summary>One QA account. The password exists only in this object and in the credentials file the command writes; it is never logged or audited.</summary>
public sealed record QaAccount(string Slot, string Role, string Email, string Password, Guid Id);

/// <summary>
/// Dedicated accounts for the staging QA suite (docs/QA_STAGING.md): one per role plus a second approver (the high-value two-approval case).
/// Created by a person with the owner connection (the <c>qa-users</c> command), with random passwords. <see cref="DisableAsync"/> is the cleanup:
/// audit rows are append-only and reference users, so accounts are never deleted; they are locked out for good and their sessions end.
/// </summary>
public sealed class QaAccountsService(EventFlowDbContext db, UserManager<ApplicationUser> users, AuditWriter audit)
{
    public const string EmailDomain = "eventflow-qa.test";

    public static readonly IReadOnlyList<(string Slot, string Role)> Slots =
    [
        ("attendee", ReferenceData.Roles.Attendee),
        ("organizer", ReferenceData.Roles.EventOrganizer),
        ("approver1", ReferenceData.Roles.EventApprover),
        ("approver2", ReferenceData.Roles.EventApprover),
        ("venue", ReferenceData.Roles.VenueManager),
        ("resource", ReferenceData.Roles.ResourceManager),
        ("admin", ReferenceData.Roles.SystemAdministrator),
    ];

    public async Task<IReadOnlyList<QaAccount>> CreateAsync(string runId, CancellationToken cancellationToken = default)
    {
        if (runId.Length is < 4 or > 16 || !runId.All(c => char.IsAsciiLetterOrDigit(c)))
        {
            throw new ArgumentException("The run id must be 4-16 letters or digits.", nameof(runId));
        }

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            foreach (var role in Slots.Select(s => s.Role).Distinct())
            {
                if (!await db.Roles.AnyAsync(r => r.Name == role, ct))
                {
                    throw new InvalidOperationException($"The role {role} does not exist: apply the schema and the reference seed first (docs/DEPLOYMENT.md step 1).");
                }
            }

            var accounts = new List<QaAccount>();
            foreach (var (slot, role) in Slots)
            {
                var email = $"qa.{slot}.{runId.ToLowerInvariant()}@{EmailDomain}";
                var password = NewPassword();
                var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
                var created = await users.CreateAsync(user, password);
                if (!created.Succeeded)
                {
                    throw new InvalidOperationException("A QA account could not be created: " + string.Join(" ", created.Errors.Select(e => e.Description)));
                }

                if (!(await users.AddToRoleAsync(user, role)).Succeeded)
                {
                    throw new InvalidOperationException($"The role {role} could not be assigned.");
                }

                db.UserProfiles.Add(new UserProfile { UserId = user.Id, FirstName = "QA", LastName = $"{slot} {runId}", TimeZone = "UTC" });
                audit.Add(AuditActions.UserCreatedByAdmin, AuditWriter.UserEntity, user.Id.ToString(), null, new { roles = new[] { role }, via = "qa-users command", runId });
                accounts.Add(new QaAccount(slot, role, email, password, user.Id));
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return (IReadOnlyList<QaAccount>)accounts;
        }, cancellationToken);
    }

    /// <summary>Locks the accounts out for good, ends their sessions and invalidates their tokens. Returns how many were disabled.</summary>
    public async Task<int> DisableAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken = default)
    {
        var ids = userIds.Distinct().ToList();
        var disabled = 0;
        foreach (var id in ids)
        {
            var user = await users.FindByIdAsync(id.ToString());
            if (user is null || user.Email is null || !user.Email.EndsWith("@" + EmailDomain, StringComparison.OrdinalIgnoreCase))
            {
                continue; // only accounts that are QA accounts, whatever the file says
            }

            await users.SetLockoutEnabledAsync(user, true);
            await users.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
            await users.UpdateSecurityStampAsync(user);
            var now = DateTime.UtcNow;
            await db.RefreshTokens.Where(t => t.UserId == id && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now).SetProperty(t => t.RevokeReason, RevokeReasons.AdminRevoked), cancellationToken);
            audit.Add(AuditActions.UserLocked, AuditWriter.UserEntity, id.ToString(), null, new { via = "qa-users command" });
            disabled++;
        }

        await db.SaveChangesAsync(cancellationToken);
        return disabled;
    }

    /// <summary>28 characters from a cryptographic generator with an upper-case letter, a lower-case letter, a digit and a symbol.</summary>
    internal static string NewPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnopqrstuvwxyz", digits = "23456789", symbols = "-_.!";
        var all = upper + lower + digits + symbols;
        var chars = new List<char> { Pick(upper), Pick(lower), Pick(digits), Pick(symbols) };
        while (chars.Count < 28)
        {
            chars.Add(Pick(all));
        }

        RandomNumberGenerator.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(chars));
        return new string([.. chars]);

        static char Pick(string set) => set[RandomNumberGenerator.GetInt32(set.Length)];
    }
}
