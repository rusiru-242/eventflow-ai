using EventFlow.Infrastructure;
using EventFlow.Infrastructure.Auth;

namespace EventFlow.Api.Seeding;

/// <summary>
/// Operator commands that run instead of the web host (docs/DEPLOYMENT.md, docs/RUNBOOK.md):
/// <list type="bullet">
/// <item><c>healthcheck</c>: GET /health/live on this container's own port; exit 0 or 1 (the Docker HEALTHCHECK; the runtime image has no curl).</item>
/// <item><c>create-admin --email E --first-name F --last-name L [--password-stdin] [--connection-name N]</c>: the first SystemAdministrator. The
/// password is typed twice at a hidden prompt, or read as one line from standard input with <c>--password-stdin</c>; never an argument,
/// never an environment variable, never a file, never logged.</item>
/// <item><c>qa-users create|disable</c>: accounts for the staging QA suite, see <see cref="QaUsersCommand"/>.</item>
/// </list>
/// </summary>
internal static class OperationsCommands
{
    public static bool IsInvoked(string[] args) =>
        args.Length > 0 && (args[0] is "healthcheck" or "create-admin" or "qa-users");

    public static async Task<int> RunAsync(string[] args) =>
        args[0] switch
        {
            "healthcheck" => await HealthCheckAsync(),
            "qa-users" => await QaUsersCommand.RunAsync(args),
            _ => await CreateAdminAsync(args),
        };

    private static async Task<int> HealthCheckAsync()
    {
        var port = Environment.GetEnvironmentVariable("PORT") ?? "8080";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var response = await http.GetAsync(new Uri($"http://127.0.0.1:{port}/health/live"));
            return response.IsSuccessStatusCode ? 0 : 1;
        }
#pragma warning disable CA1031 // Any failure means "not healthy".
        catch (Exception)
#pragma warning restore CA1031
        {
            return 1;
        }
    }

    internal static bool TryParseCreateAdmin(string[] args, out string email, out string first, out string last, out bool passwordStdin, out string connectionName)
    {
        email = first = last = "";
        passwordStdin = false;
        connectionName = DependencyInjection.MigrationsConnectionName;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--email" when i + 1 < args.Length:
                    email = args[++i];
                    break;
                case "--first-name" when i + 1 < args.Length:
                    first = args[++i];
                    break;
                case "--last-name" when i + 1 < args.Length:
                    last = args[++i];
                    break;
                case "--password-stdin":
                    passwordStdin = true;
                    break;
                case "--connection-name" when i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]):
                    connectionName = args[++i];
                    break;
                default:
                    return false;
            }
        }

        return email.Length > 0 && first.Length > 0 && last.Length > 0;
    }

    private static async Task<int> CreateAdminAsync(string[] args)
    {
        if (!TryParseCreateAdmin(args, out var email, out var first, out var last, out var passwordStdin, out var connectionName))
        {
            await Console.Error.WriteLineAsync(
                "Usage: dotnet EventFlow.Api.dll create-admin --email <address> --first-name <name> --last-name <name> [--password-stdin] [--connection-name <name>]\n" +
                "The password is asked for at a hidden prompt (or read from standard input with --password-stdin).");
            return 2;
        }

        var password = passwordStdin ? await Console.In.ReadLineAsync() : ReadHidden();
        if (string.IsNullOrEmpty(password))
        {
            await Console.Error.WriteLineAsync("No password given.");
            return 2;
        }

        var environmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? Environments.Production;
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], EnvironmentName = environmentName, ApplicationName = typeof(OperationsCommands).Assembly.GetName().Name });
        builder.Configuration.AddEnvironmentVariables();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Persistence:AuditEnabled"] = "false" });
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
        builder.Services.AddInfrastructure(builder.Configuration, connectionName);
        builder.Services.AddIdentityAndTokens(builder.Configuration, isDevelopment: false);
        using var host = builder.Build();

        if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString(connectionName)))
        {
            await Console.Error.WriteLineAsync($"ConnectionStrings__{connectionName} is not set in this shell (never printed; see docs/DEPLOYMENT.md).");
            return 1;
        }

        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<AdminBootstrapService>().CreateFirstAdministratorAsync(email, first, last, password);
            switch (result.Outcome)
            {
                case AdminBootstrapOutcome.Created:
                    await Console.Out.WriteLineAsync($"Administrator created: {email.Trim()} (id {result.UserId}). Sign in on the web app, then add other staff there.");
                    return 0;
                case AdminBootstrapOutcome.AdministratorAlreadyExists:
                    await Console.Error.WriteLineAsync("A SystemAdministrator already exists: nothing was changed. Create further staff in the web app (Admin > Users).");
                    return 3;
                case AdminBootstrapOutcome.EmailTaken:
                    await Console.Error.WriteLineAsync("An account with this e-mail address already exists: nothing was changed.");
                    return 3;
                default:
                    await Console.Error.WriteLineAsync("Not created: " + string.Join(" ", result.Problems));
                    return 2;
            }
        }
#pragma warning disable CA1031 // Command-line entry point: report the type and message (never the connection string or the password).
        catch (Exception ex)
#pragma warning restore CA1031
        {
            await Console.Error.WriteLineAsync($"create-admin failed: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    /// <summary>Reads a password from the console without echoing it, twice; empty when the two differ or no terminal is attached.</summary>
    private static string ReadHidden()
    {
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("No terminal: pipe the password on standard input with --password-stdin.");
            return "";
        }

        var first = Prompt("Password: ");
        var second = Prompt("Repeat the password: ");
        if (!string.Equals(first, second, StringComparison.Ordinal))
        {
            Console.Error.WriteLine("The two entries differ.");
            return "";
        }

        return first;
    }

    private static string Prompt(string text)
    {
        Console.Error.Write(text);
        var buffer = new System.Text.StringBuilder();
        while (Console.ReadKey(intercept: true) is { } key && key.Key != ConsoleKey.Enter)
        {
            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0)
                {
                    buffer.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
            }
        }

        Console.Error.WriteLine();
        return buffer.ToString();
    }
}
