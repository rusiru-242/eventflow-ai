using System.Data.Common;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using EventFlow.Infrastructure;
using EventFlow.Infrastructure.Auth;

namespace EventFlow.Api.Seeding;

/// <summary>
/// <c>qa-users create|disable --confirm-host &lt;database host&gt; [--file path] [--run-id id] [--connection-name N]</c> (docs/QA_STAGING.md).
/// <list type="bullet">
/// <item><c>create</c>: seven QA accounts (attendee, organizer, two approvers, venue manager, resource manager, administrator) with random passwords. The
/// passwords go ONLY into the credentials file (default <c>%TEMP%/eventflow-qa/credentials.json</c>, owner-only permissions, refused inside a git work tree, never
/// overwritten); they are never printed, logged or audited.</item>
/// <item><c>disable</c>: locks the accounts listed in the file out for good (audit rows are append-only, so accounts are never deleted).</item>
/// </list>
/// The owner connection string comes from the shell's <c>ConnectionStrings__MigrationsConnection</c> only. <c>--confirm-host</c> must equal the host in it, so the
/// command cannot be pointed at a database by accident.
/// </summary>
internal static class QaUsersCommand
{
    private sealed record FileAccount(string Slot, string Role, string Email, string Password, Guid Id);
    private sealed record CredentialsFile(int Version, DateTime CreatedAtUtc, string RunId, string DatabaseHost, List<FileAccount> Accounts);

    public static string DefaultFile => Path.Combine(Path.GetTempPath(), "eventflow-qa", "credentials.json");

    internal static bool TryParse(string[] args, out string verb, out string confirmHost, out string file, out string runId, out string connectionName)
    {
        verb = args.Length > 1 ? args[1] : "";
        confirmHost = "";
        file = Environment.GetEnvironmentVariable("QA_CREDENTIALS_FILE") is { Length: > 0 } fromEnv ? fromEnv : DefaultFile;
        runId = Guid.NewGuid().ToString("N")[..8];
        connectionName = DependencyInjection.MigrationsConnectionName;
        for (var i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--confirm-host" when i + 1 < args.Length:
                    confirmHost = args[++i];
                    break;
                case "--file" when i + 1 < args.Length:
                    file = args[++i];
                    break;
                case "--run-id" when i + 1 < args.Length:
                    runId = args[++i];
                    break;
                case "--connection-name" when i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]):
                    connectionName = args[++i];
                    break;
                default:
                    return false;
            }
        }

        return verb is "create" or "disable" && confirmHost.Length > 0;
    }

    internal static bool InsideGitWorkTree(string path)
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(path)) ?? "."); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
            {
                return true;
            }
        }

        return false;
    }

    public static async Task<int> RunAsync(string[] args)
    {
        if (!TryParse(args, out var verb, out var confirmHost, out var file, out var runId, out var connectionName))
        {
            await Console.Error.WriteLineAsync(
                "Usage: dotnet EventFlow.Api.dll qa-users create|disable --confirm-host <database host> [--file <path>] [--run-id <4-16 letters/digits>] [--connection-name <name>]\n" +
                "Needs ConnectionStrings__MigrationsConnection (the owner) in this shell only. See docs/QA_STAGING.md.");
            return 2;
        }

        var environmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? Environments.Production;
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], EnvironmentName = environmentName, ApplicationName = typeof(QaUsersCommand).Assembly.GetName().Name });
        builder.Configuration.AddEnvironmentVariables();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Persistence:AuditEnabled"] = "false" });
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
        builder.Services.AddInfrastructure(builder.Configuration, connectionName);
        builder.Services.AddIdentityAndTokens(builder.Configuration, isDevelopment: false);
        using var host = builder.Build();

        var connection = builder.Configuration.GetConnectionString(connectionName);
        if (string.IsNullOrWhiteSpace(connection))
        {
            await Console.Error.WriteLineAsync($"ConnectionStrings__{connectionName} is not set in this shell (never printed; see docs/QA_STAGING.md).");
            return 1;
        }

        var actualHost = new DbConnectionStringBuilder { ConnectionString = connection }.TryGetValue("Host", out var h) ? h?.ToString() ?? "" : "";
        if (!string.Equals(actualHost, confirmHost, StringComparison.OrdinalIgnoreCase))
        {
            await Console.Error.WriteLineAsync("--confirm-host does not match the database host of the connection string in this shell: nothing was done.");
            return 2;
        }

        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<QaAccountsService>();
            return verb == "create" ? await CreateAsync(service, runId, actualHost, file) : await DisableAsync(service, file, actualHost);
        }
#pragma warning disable CA1031 // Command-line entry point: report the type and message (never the connection string or a password).
        catch (Exception ex)
#pragma warning restore CA1031
        {
            await Console.Error.WriteLineAsync($"qa-users {verb} failed: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> CreateAsync(QaAccountsService service, string runId, string databaseHost, string file)
    {
        file = Path.GetFullPath(file);
        if (InsideGitWorkTree(file))
        {
            await Console.Error.WriteLineAsync("Refusing to write credentials inside a git work tree. Use a path outside the repository (default: the temp folder).");
            return 2;
        }

        if (File.Exists(file))
        {
            await Console.Error.WriteLineAsync("The credentials file already exists: run 'qa-users disable' for it first, or choose another --file. Nothing was created.");
            return 3;
        }

        var accounts = await service.CreateAsync(runId);
        var content = new CredentialsFile(1, DateTime.UtcNow, runId, databaseHost, [.. accounts.Select(a => new FileAccount(a.Slot, a.Role, a.Email, a.Password, a.Id))]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(stream, content, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
        }

        RestrictToCurrentUser(file);
        await Console.Out.WriteLineAsync($"Created {accounts.Count} QA accounts (run {runId}). Credentials are in {file} (owner-only; passwords are not shown).");
        return 0;
    }

    private static async Task<int> DisableAsync(QaAccountsService service, string file, string databaseHost)
    {
        file = Path.GetFullPath(file);
        if (!File.Exists(file))
        {
            await Console.Error.WriteLineAsync("The credentials file does not exist: nothing to disable.");
            return 3;
        }

        var content = JsonSerializer.Deserialize<CredentialsFile>(await File.ReadAllTextAsync(file), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (content is null || !string.Equals(content.DatabaseHost, databaseHost, StringComparison.OrdinalIgnoreCase))
        {
            await Console.Error.WriteLineAsync("The credentials file belongs to another database host: nothing was done.");
            return 2;
        }

        var disabled = await service.DisableAsync(content.Accounts.Select(a => a.Id));
        File.Delete(file);
        await Console.Out.WriteLineAsync($"Disabled {disabled} QA accounts (locked out, sessions ended) and deleted the credentials file.");
        return 0;
    }

    private static void RestrictToCurrentUser(string file)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var info = new FileInfo(file);
                var security = new FileSecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
                info.SetAccessControl(security);
            }
            else
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
#pragma warning disable CA1031 // Best effort: the folder is already inside the user's own temp directory.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Console.Error.WriteLine($"Could not restrict the permissions of the credentials file ({ex.GetType().Name}); check them yourself.");
        }
    }
}
