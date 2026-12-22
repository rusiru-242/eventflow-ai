using EventFlow.Domain.Access;
using EventFlow.Infrastructure.Identity;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Auth;

public enum AdminBootstrapOutcome
{
    Created,
    AdministratorAlreadyExists,
    EmailTaken,
    InvalidInput,
}

public sealed record AdminBootstrapResult(AdminBootstrapOutcome Outcome, Guid? UserId, IReadOnlyList<string> Problems);

/// <summary>
/// Creates the FIRST SystemAdministrator of a deployment (the <c>create-admin</c> command; docs/DEPLOYMENT.md). One-time by design: it
/// refuses when an administrator already exists, serialised by an advisory lock so two runs cannot both succeed. The password is checked
/// by the normal password policy, hashed by Identity, and never logged or audited; the e-mail is confirmed (no e-mail delivery is
/// needed to sign in the first time). Run by a person against the owner connection; never from the web.
/// </summary>
public sealed class AdminBootstrapService(
    EventFlowDbContext db, UserManager<ApplicationUser> userManager, AuditWriter audit)
{
    public async Task<AdminBootstrapResult> CreateFirstAdministratorAsync(
        string email, string firstName, string lastName, string password, CancellationToken cancellationToken = default)
    {
        var address = (email ?? "").Trim();
        if (address.Length is 0 or > 254 || !address.Contains('@', StringComparison.Ordinal) || address.Any(char.IsWhiteSpace) ||
            string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) || firstName.Length > 100 || lastName.Length > 100)
        {
            return new AdminBootstrapResult(AdminBootstrapOutcome.InvalidInput, null, ["A valid e-mail address, first name and last name are required."]);
        }

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('eventflow:bootstrap-admin', 0))", ct);

            if (!await db.Roles.AnyAsync(r => r.Name == ReferenceData.Roles.SystemAdministrator, ct))
            {
                throw new InvalidOperationException(
                    "The SystemAdministrator role does not exist: apply the schema and the reference seed first (docs/DEPLOYMENT.md step 1).");
            }

            var anyAdmin = await (from ur in db.UserRoles
                                  join r in db.Roles on ur.RoleId equals r.Id
                                  where r.Name == ReferenceData.Roles.SystemAdministrator
                                  select ur.UserId).AnyAsync(ct);
            if (anyAdmin)
            {
                return new AdminBootstrapResult(AdminBootstrapOutcome.AdministratorAlreadyExists, null, []);
            }

            if (await userManager.FindByEmailAsync(address) is not null)
            {
                return new AdminBootstrapResult(AdminBootstrapOutcome.EmailTaken, null, []);
            }

            var user = new ApplicationUser { UserName = address, Email = address, EmailConfirmed = true };
            var created = await userManager.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                // Identity's descriptions are about the password rules ("Password must ..."), never the value.
                return new AdminBootstrapResult(AdminBootstrapOutcome.InvalidInput, null, [.. created.Errors.Select(e => e.Description)]);
            }

            var role = await userManager.AddToRoleAsync(user, ReferenceData.Roles.SystemAdministrator);
            if (!role.Succeeded)
            {
                throw new InvalidOperationException("The SystemAdministrator role could not be assigned.");
            }

            db.UserProfiles.Add(new UserProfile { UserId = user.Id, FirstName = firstName.Trim(), LastName = lastName.Trim(), TimeZone = "UTC" });
            audit.Add(AuditActions.UserCreatedByAdmin, AuditWriter.UserEntity, user.Id.ToString(), null, new { roles = new[] { ReferenceData.Roles.SystemAdministrator }, via = "create-admin command" });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new AdminBootstrapResult(AdminBootstrapOutcome.Created, user.Id, []);
        }, cancellationToken);
    }
}
