using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Web;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;

namespace EventFlow.IntegrationTests.Auth;

/// <summary>
/// A fresh seeded database (demo users) and the API connected to it as the runtime role eventflow_app.
/// Account e-mails and every log event are captured in memory.
/// </summary>
public sealed class AuthFixture : IAsyncLifetime
{
    public SeededDatabaseFixture Database { get; } = new();

    public CapturingEmailSender Emails { get; } = new();

    public LogCapture Logs { get; } = new();

    /// <summary>Database commands that failed with a deadlock, in every API instance of this fixture (retried ones included).</summary>
    public DeadlockRecorder Deadlocks { get; } = new();

    public DatabaseApiFactory Factory { get; private set; } = null!;

    public string DemoPassword => Database.DemoPassword;

    /// <summary>Per-fixture memo (e.g. one login per demo user for table-driven tests).</summary>
    public ConcurrentDictionary<string, Lazy<Task<TokenBody>>> Logins { get; } = new(StringComparer.Ordinal);

    /// <summary>Logs a demo user in once per fixture and reuses the tokens.</summary>
    public Task<TokenBody> DemoLoginAsync(string email) =>
        Logins.GetOrAdd(email, e => new Lazy<Task<TokenBody>>(() => AuthApi.LoginAsync(Client(), e, DemoPassword))).Value;

    public async Task InitializeAsync()
    {
        await Database.InitializeAsync();
        Factory = CreateFactory();
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Database.DisposeAsync();
    }

    /// <summary>Another API instance on the same database; settings are applied last.</summary>
    public DatabaseApiFactory CreateFactory(Action<Dictionary<string, string?>>? settings = null)
    {
        var factory = new DatabaseApiFactory(Database.AppConnectionString);
        factory.Settings["Serilog:MinimumLevel:Default"] = "Debug";
        factory.Settings["Serilog:MinimumLevel:Override:Microsoft.AspNetCore"] = "Debug";
        settings?.Invoke(factory.Settings);
        factory.ConfigureServices = services =>
        {
            services.AddSingleton<IAccountEmailSender>(Emails);
            services.AddSingleton<ILogEventSink>(Logs);
            services.ConfigureDbContext<EventFlowDbContext>(options => options.AddInterceptors(Deadlocks));
        };
        return factory;
    }

    public HttpClient Client(WebApplicationFactory<Program>? factory = null) =>
        (factory ?? Factory).CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    /// <summary>Registers a user through the API and confirms the e-mail with the captured link.</summary>
    public async Task<(string Email, string Password)> CreateConfirmedUserAsync(HttpClient client, string? prefix = null)
    {
        var email = $"{prefix ?? "user"}-{Guid.NewGuid():N}@example.test";
        var password = "Pw1!" + Guid.NewGuid().ToString("N")[..12];
        var response = await AuthApi.PostAsync(client, "/api/v1/auth/register",
            new { email, password, firstName = "Test", lastName = "User", timeZone = "Asia/Colombo" });
        response.EnsureSuccessStatusCode();

        var (userId, token) = Emails.LastLink(CapturingEmailSender.Confirmation, email);
        (await AuthApi.PostAsync(client, "/api/v1/auth/confirm-email", new { userId, token })).EnsureSuccessStatusCode();
        return (email, password);
    }
}

/// <summary>Records account e-mails instead of sending them.</summary>
public sealed class CapturingEmailSender : IAccountEmailSender
{
    public const string Confirmation = "confirmation";
    public const string PasswordReset = "reset";
    public const string AlreadyRegistered = "already-registered";

    public ConcurrentQueue<(string Kind, string Email, Uri? Link)> Sent { get; } = new();

    public bool IsConfigured => true;

    public Task SendConfirmationLinkAsync(string email, Uri link, CancellationToken cancellationToken = default) =>
        Record(Confirmation, email, link);

    public Task SendPasswordResetLinkAsync(string email, Uri link, CancellationToken cancellationToken = default) =>
        Record(PasswordReset, email, link);

    public Task SendAlreadyRegisteredNoticeAsync(string email, CancellationToken cancellationToken = default) =>
        Record(AlreadyRegistered, email, null);

    public int Count(string kind, string email) =>
        Sent.Count(m => m.Kind == kind && string.Equals(m.Email, email, StringComparison.OrdinalIgnoreCase));

    /// <summary>userId and token from the last link of a kind sent to an address.</summary>
    public (Guid UserId, string Token) LastLink(string kind, string email)
    {
        var link = Sent.Last(m => m.Kind == kind && string.Equals(m.Email, email, StringComparison.OrdinalIgnoreCase)).Link!;
        var query = HttpUtility.ParseQueryString(link.Query);
        return (Guid.Parse(query["userId"]!), query["token"]!);
    }

    private Task Record(string kind, string email, Uri? link)
    {
        Sent.Enqueue((kind, email, link));
        return Task.CompletedTask;
    }
}

/// <summary>Every Serilog event of the API, rendered with its properties and exception.</summary>
public sealed class LogCapture : ILogEventSink
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyCollection<string> Lines => _lines;

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        var properties = string.Join(" ", logEvent.Properties.Select(p => $"{p.Key}={p.Value}"));
        _lines.Enqueue($"{logEvent.Level} {logEvent.RenderMessage()} {properties} {logEvent.Exception}");
    }
}

public sealed record TokenBody(
    string AccessToken, DateTimeOffset AccessTokenExpiresAt, string TokenType, string? RefreshToken, DateTimeOffset? RefreshTokenExpiresAt);

public sealed record MeBody(
    Guid Id, string Email, string FirstName, string LastName, string TimeZone, List<string> Roles, List<string> Permissions);

/// <summary>HTTP helpers. Cookies are handled by hand (the refresh cookie is Secure outside Development).</summary>
public static class AuthApi
{
    public const string RefreshCookie = "ef_refresh";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Task<HttpResponseMessage> PostAsync(
        HttpClient client, string url, object? body = null, string? accessToken = null, bool mobile = false, string? cookie = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(url, UriKind.Relative))
        {
            Content = body is null ? null : JsonContent.Create(body, options: Json),
        };
        Decorate(request, accessToken, mobile, cookie);
        return client.SendAsync(request);
    }

    public static Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string url, object? body = null, string? accessToken = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative))
        {
            Content = body is null ? null : JsonContent.Create(body, options: Json),
        };
        Decorate(request, accessToken, mobile: false, cookie: null);
        return client.SendAsync(request);
    }

    public static Task<HttpResponseMessage> GetAsync(HttpClient client, string url, string? accessToken) =>
        SendAsync(client, HttpMethod.Get, url, null, accessToken);

    public static async Task<TokenBody> LoginAsync(HttpClient client, string email, string password, bool mobile = true)
    {
        var response = await PostAsync(client, "/api/v1/auth/login", new { email, password }, mobile: mobile);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TokenBody>(Json))!;
    }

    public static Task<HttpResponseMessage> RefreshMobileAsync(HttpClient client, string? refreshToken) =>
        PostAsync(client, "/api/v1/auth/refresh", new { refreshToken }, mobile: true);

    public static async Task<MeBody> MeAsync(HttpClient client, string accessToken)
    {
        var response = await GetAsync(client, "/api/v1/me", accessToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MeBody>(Json))!;
    }

    /// <summary>The Set-Cookie header line for the refresh cookie, or null.</summary>
    public static string? RefreshCookieHeader(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith(RefreshCookie + "=", StringComparison.Ordinal))
            : null;

    public static string? RefreshCookieValue(HttpResponseMessage response) =>
        RefreshCookieHeader(response)?.Split(';')[0][(RefreshCookie.Length + 1)..];

    private static void Decorate(HttpRequestMessage request, string? accessToken, bool mobile, string? cookie)
    {
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (mobile)
        {
            request.Headers.Add("X-Client", "mobile");
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", $"{RefreshCookie}={cookie}");
        }
    }
}
