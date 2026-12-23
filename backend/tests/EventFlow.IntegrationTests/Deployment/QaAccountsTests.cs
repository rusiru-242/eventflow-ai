using EventFlow.Infrastructure;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Identity;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Deployment;

/// <summary>The accounts behind the staging QA suite: one per role with random passwords, never audited with a password, disabled (not deleted) by the cleanup.</summary>
public class QaAccountsTests
{
    private static async Task<ServiceProvider> NewAsync()
    {
        var database = await PostgresServer.CreateDatabaseAsync(fromTemplate: true);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:" + DependencyInjection.MigrationsConnectionName] = PostgresServer.OwnerConnectionString(database),
            ["Persistence:AuditEnabled"] = "false",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration, DependencyInjection.MigrationsConnectionName);
        services.AddIdentityAndTokens(configuration, isDevelopment: false);
        var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync(new SeedRequest(false, "Production"));
        return provider;
    }

    [Fact]
    public async Task Seven_accounts_one_per_role_with_distinct_random_passwords_that_work()
    {
        await using var services = await NewAsync();
        await using var scope = services.CreateAsyncScope();
        var accounts = await scope.ServiceProvider.GetRequiredService<QaAccountsService>().CreateAsync("run12345");

        accounts.Should().HaveCount(7);
        accounts.Select(a => a.Role).Should().BeEquivalentTo(
            ["Attendee", "EventOrganizer", "EventApprover", "EventApprover", "VenueManager", "ResourceManager", "SystemAdministrator"]);
        accounts.Select(a => a.Password).Distinct().Should().HaveCount(7);
        accounts.Should().OnlyContain(a => a.Password.Length == 28 && a.Email.EndsWith("@eventflow-qa.test", StringComparison.Ordinal));

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        foreach (var account in accounts)
        {
            var user = (await users.FindByIdAsync(account.Id.ToString()))!;
            (await users.CheckPasswordAsync(user, account.Password)).Should().BeTrue(account.Slot);
            user.EmailConfirmed.Should().BeTrue();
            (await users.GetRolesAsync(user)).Should().ContainSingle().Which.Should().Be(account.Role);
        }

        var db = scope.ServiceProvider.GetRequiredService<EventFlowDbContext>();
        var audit = string.Join('\n', await db.AuditLogs.AsNoTracking().Select(a => a.Action + a.Changes).ToListAsync());
        accounts.Should().OnlyContain(a => !audit.Contains(a.Password, StringComparison.Ordinal), "no password reaches the audit trail");
    }

    [Fact]
    public async Task Disabling_locks_the_qa_accounts_out_for_good_and_ignores_any_other_account()
    {
        await using var services = await NewAsync();
        await using var scope = services.CreateAsyncScope();
        var qa = scope.ServiceProvider.GetRequiredService<QaAccountsService>();
        var accounts = await qa.CreateAsync("run54321");
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var other = new ApplicationUser { UserName = "real.person@example.org", Email = "real.person@example.org", EmailConfirmed = true };
        (await users.CreateAsync(other, "Aa1-" + Guid.NewGuid().ToString("N"))).Succeeded.Should().BeTrue();

        // An account that has signed in holds a live refresh token: disabling must revoke it (the table requires a reason with the time).
        var dbForTokens = scope.ServiceProvider.GetRequiredService<EventFlowDbContext>();
        dbForTokens.RefreshTokens.Add(new EventFlow.Domain.Access.RefreshToken
        {
            UserId = accounts[0].Id,
            TokenHash = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32),
            FamilyId = Guid.NewGuid(),
            ExpiresAt = DateTime.UtcNow.AddDays(1),
        });
        await dbForTokens.SaveChangesAsync();

        var disabled = await qa.DisableAsync(accounts.Select(a => a.Id).Append(other.Id));

        disabled.Should().Be(7);
        foreach (var account in accounts)
        {
            var user = (await users.FindByIdAsync(account.Id.ToString()))!;
            (await users.IsLockedOutAsync(user)).Should().BeTrue(account.Slot);
        }

        (await users.IsLockedOutAsync((await users.FindByIdAsync(other.Id.ToString()))!)).Should().BeFalse("a non-QA account is never touched");
        (await dbForTokens.RefreshTokens.AsNoTracking().Where(t => t.UserId == accounts[0].Id).ToListAsync())
            .Should().OnlyContain(t => t.RevokedAt != null && t.RevokeReason != null);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("has space")]
    [InlineData("way-too-long-run-identifier")]
    public async Task A_bad_run_id_is_refused(string runId)
    {
        await using var services = await NewAsync();
        await using var scope = services.CreateAsyncScope();
        var act = () => scope.ServiceProvider.GetRequiredService<QaAccountsService>().CreateAsync(runId);
        await act.Should().ThrowAsync<ArgumentException>();
    }
}
