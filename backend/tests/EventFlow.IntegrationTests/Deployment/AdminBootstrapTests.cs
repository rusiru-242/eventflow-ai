using System.Security.Cryptography;
using EventFlow.Infrastructure;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Identity;
using EventFlow.Infrastructure.Persistence.Seeding;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EventFlow.IntegrationTests.Deployment;

/// <summary>
/// The one-time <c>create-admin</c> path: creates the first SystemAdministrator on a database that has the schema and the reference data,
/// refuses a second one, applies the password policy, leaves no password or hash in the audit trail or the logs, and is safe to race.
/// </summary>
public class AdminBootstrapTests
{
    private static string StrongPassword() => "Aa1-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));

    private sealed class LogSink : ILoggerProvider, ILogger
    {
        public List<string> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines)
            {
                Lines.Add(formatter(state, exception) + exception);
            }
        }

        public void Dispose()
        {
        }
    }

    private static async Task<(ServiceProvider Services, string Database, LogSink Log)> NewAsync()
    {
        var database = await PostgresServer.CreateDatabaseAsync(fromTemplate: true);
        var log = new LogSink();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:" + DependencyInjection.MigrationsConnectionName] = PostgresServer.OwnerConnectionString(database),
            ["Persistence:AuditEnabled"] = "false",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(log).SetMinimumLevel(LogLevel.Trace));
        services.AddInfrastructure(configuration, DependencyInjection.MigrationsConnectionName);
        services.AddIdentityAndTokens(configuration, isDevelopment: false);
        var provider = services.BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync(new SeedRequest(false, "Production"));
        }

        return (provider, database, log);
    }

    private static async Task<AdminBootstrapResult> CreateAsync(ServiceProvider services, string email, string password)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdminBootstrapService>().CreateFirstAdministratorAsync(email, "First", "Admin", password);
    }

    [Fact]
    public async Task The_first_administrator_is_created_confirmed_with_the_role_a_profile_and_a_working_password()
    {
        var (services, database, log) = await NewAsync();
        await using var _ = services;
        var password = StrongPassword();

        var result = await CreateAsync(services, "owner@example.org", password);

        result.Outcome.Should().Be(AdminBootstrapOutcome.Created);
        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync("owner@example.org"))!;
        user.EmailConfirmed.Should().BeTrue();
        (await users.IsInRoleAsync(user, ReferenceData.Roles.SystemAdministrator)).Should().BeTrue();
        (await users.CheckPasswordAsync(user, password)).Should().BeTrue();
        user.PasswordHash.Should().NotContain(password);
        var owner = Npgsql.NpgsqlDataSource.Create(PostgresServer.OwnerConnectionString(database));
        await using var _owner = owner;
        await using var command = owner.CreateCommand("SELECT count(*) FROM user_profiles WHERE first_name = 'First'");
        ((long)(await command.ExecuteScalarAsync())!).Should().Be(1);
        await using var audit = owner.CreateCommand("SELECT coalesce(string_agg(changes::text || action, ' '), '') FROM audit_logs");
        var trail = (string)(await audit.ExecuteScalarAsync())!;
        trail.Should().Contain("create-admin").And.NotContain(password);
        log.Lines.Should().NotContain(l => l.Contains(password, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_second_administrator_is_refused_and_nothing_changes()
    {
        var (services, _, _) = await NewAsync();
        await using var _ = services;
        (await CreateAsync(services, "owner@example.org", StrongPassword())).Outcome.Should().Be(AdminBootstrapOutcome.Created);

        var second = await CreateAsync(services, "someone.else@example.org", StrongPassword());

        second.Outcome.Should().Be(AdminBootstrapOutcome.AdministratorAlreadyExists);
        await using var scope = services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync("someone.else@example.org")).Should().BeNull();
    }

    [Theory]
    [InlineData("short1A!")]
    [InlineData("alllowercaseletters")]
    [InlineData("1234567890123")]
    public async Task A_weak_password_is_refused_without_echoing_it(string weak)
    {
        var (services, _, log) = await NewAsync();
        await using var _ = services;

        var result = await CreateAsync(services, "owner@example.org", weak);

        result.Outcome.Should().Be(AdminBootstrapOutcome.InvalidInput);
        result.Problems.Should().NotBeEmpty().And.NotContain(p => p.Contains(weak, StringComparison.Ordinal));
        log.Lines.Should().NotContain(l => l.Contains(weak, StringComparison.Ordinal));
        await using var scope = services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync("owner@example.org")).Should().BeNull();
    }

    [Theory]
    [InlineData("not-an-address", "A", "B")]
    [InlineData("a b@example.org", "A", "B")]
    [InlineData("a@example.org", "", "B")]
    [InlineData("a@example.org", "A", " ")]
    public async Task Invalid_input_is_refused(string email, string first, string last)
    {
        var (services, _, _) = await NewAsync();
        await using var _ = services;
        await using var scope = services.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<AdminBootstrapService>().CreateFirstAdministratorAsync(email, first, last, StrongPassword());

        result.Outcome.Should().Be(AdminBootstrapOutcome.InvalidInput);
    }

    [Fact]
    public async Task Two_simultaneous_runs_create_exactly_one_administrator()
    {
        var (services, database, _) = await NewAsync();
        await using var _ = services;

        var results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(i => CreateAsync(services, $"owner{i}@example.org", StrongPassword())));

        results.Count(r => r.Outcome == AdminBootstrapOutcome.Created).Should().Be(1);
        results.Count(r => r.Outcome == AdminBootstrapOutcome.AdministratorAlreadyExists).Should().Be(3);
        await using var owner = Npgsql.NpgsqlDataSource.Create(PostgresServer.OwnerConnectionString(database));
        await using var command = owner.CreateCommand("SELECT count(*) FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.name = 'SystemAdministrator'");
        ((long)(await command.ExecuteScalarAsync())!).Should().Be(1);
    }

    [Fact]
    public async Task Without_the_reference_data_the_command_says_what_to_do()
    {
        var database = await PostgresServer.CreateDatabaseAsync(fromTemplate: true);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:" + DependencyInjection.MigrationsConnectionName] = PostgresServer.OwnerConnectionString(database),
            ["Persistence:AuditEnabled"] = "false",
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddLogging();
        services.AddInfrastructure(configuration, DependencyInjection.MigrationsConnectionName);
        services.AddIdentityAndTokens(configuration, isDevelopment: false);
        await using var provider = services.BuildServiceProvider();

        var act = () => CreateAsync(provider, "owner@example.org", StrongPassword());

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*reference seed*");
    }
}
