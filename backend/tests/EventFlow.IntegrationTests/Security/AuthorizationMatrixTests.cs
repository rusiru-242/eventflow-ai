using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EventFlow.IntegrationTests.Ai;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Security;

/// <summary>
/// The authorization matrix, generated from the committed <c>openapi/v1.json</c>: every operation of the API against every
/// kind of caller. Each operation must have a declared expectation (the feature catalog of <see cref="EndpointPermissionTests"/>
/// plus the account/system endpoints below); a new endpoint without one fails here, so CI cannot pass with an unreviewed route.
/// <list type="bullet">
/// <item>Guest (no token): 401 on everything that is not declared anonymous.</item>
/// <item>The six roles: swept over the feature catalog by <see cref="EndpointPermissionTests"/>; here over the account endpoints.</item>
/// <item>Service identity (the AI service's token): 401/403 on every human endpoint; on its own endpoints only with the right scope.</item>
/// </list>
/// </summary>
public partial class AuthorizationMatrixTests(AuthFixture fixture) : IClassFixture<AuthFixture>, IAsyncLifetime
{
    private AiKit ai = null!;

    /// <summary>The AI service's token is signed with the AI host's own secret, so service-identity requests go to that host (same database).</summary>
    public Task InitializeAsync()
    {
        ai = new AiKit(fixture);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await ai.DisposeAsync();

    /// <summary>Public endpoints whose own answer to an empty request is a 401 (an unknown refresh token), not the authentication challenge.</summary>
    private static readonly string[] AnonymousButChallenging = ["auth/refresh"];

    private const string Id = "00000000-0000-0000-0000-0000000000aa";

    /// <summary>Operations outside the feature catalog: sign-in flow, the caller's own account, health.</summary>
    private static readonly (string Method, string Route, string[] Policy, bool ChangesTheCallersAccount)[] Account =
    [
        ("POST", "auth/register", [EndpointPermissionTests.Anonymous], false),
        ("POST", "auth/login", [EndpointPermissionTests.Anonymous], false),
        ("POST", "auth/refresh", [EndpointPermissionTests.Anonymous], false),
        ("POST", "auth/logout", [EndpointPermissionTests.Authenticated], true),
        ("POST", "auth/logout-all", [EndpointPermissionTests.Authenticated], true),
        ("POST", "auth/confirm-email", [EndpointPermissionTests.Anonymous], false),
        ("POST", "auth/forgot-password", [EndpointPermissionTests.Anonymous], false),
        ("POST", "auth/reset-password", [EndpointPermissionTests.Anonymous], false),
        ("GET", "me", [EndpointPermissionTests.Authenticated], false),
        ("PUT", "me/profile", [EndpointPermissionTests.Authenticated], true),
        ("POST", "me/change-password", [EndpointPermissionTests.Authenticated], true),
        ("GET", "ping", [EndpointPermissionTests.Anonymous], false),
    ];

    private static readonly string[] HealthRoutes = ["/health", "/health/ready", "/health/live"];

    private static readonly string[] Roles =
        [EventKit.Attendee, EventKit.Organizer, EventKit.VenueManager, EventKit.ResourceManager, EventKit.Approver, EventKit.Admin];

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Parameter();

    private static string Key(string route) => Parameter().Replace(route.Trim('/'), "{}");

    public sealed record Operation(string Method, string Path, string[] Policy, bool ChangesTheCallersAccount)
    {
        public override string ToString() => $"{Method} {Path}";
    }

    private static IReadOnlyList<(string Method, string Path)> OpenApiOperations()
    {
        var document = JsonNode.Parse(File.ReadAllText(OpenApiDocumentTests.CommittedPath))!;
        return [.. document["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject()
            .Where(m => m.Key is "get" or "post" or "put" or "patch" or "delete")
            .Select(m => (Method: m.Key.ToUpperInvariant(), Path: p.Key)))];
    }

    /// <summary>The declared expectation of an OpenAPI operation, or null when nobody declared one.</summary>
    private static string[]? Declared(string method, string path, out bool changesAccount)
    {
        changesAccount = false;
        if (HealthRoutes.Contains(path, StringComparer.Ordinal) && method == "GET")
        {
            return [EndpointPermissionTests.Anonymous];
        }

        var key = Key(path.Replace("/api/v1/", "", StringComparison.Ordinal));
        var feature = EndpointPermissionTests.Catalog.FirstOrDefault(c => c.Method == method && Key(c.Route) == key);
        if (feature.Permissions is not null)
        {
            return feature.Permissions;
        }

        var account = Account.FirstOrDefault(a => a.Method == method && Key(a.Route) == key);
        changesAccount = account.ChangesTheCallersAccount;
        return account.Policy;
    }

    public static TheoryData<Operation> Operations()
    {
        var data = new TheoryData<Operation>();
        foreach (var (method, path) in OpenApiOperations())
        {
            data.Add(new Operation(method, path, Declared(method, path, out var changes) ?? [], changes));
        }

        return data;
    }

    private static string Url(string path) => Parameter().Replace(path, m => m.Value == "{slug}" ? "no-such-event" : Id);

    private static HttpRequestMessage Request(Operation op, string? token)
    {
        var request = new HttpRequestMessage(new HttpMethod(op.Method), new Uri(Url(op.Path), UriKind.Relative));
        if (token is not null)
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }

        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (op.Method is "POST" or "PUT" or "PATCH")
        {
            request.Content = System.Net.Http.Json.JsonContent.Create(new { });
        }

        return request;
    }

    [Fact]
    public void Every_operation_of_the_api_has_a_declared_expectation_and_every_declaration_is_a_real_operation()
    {
        var operations = OpenApiOperations();
        var undeclared = operations.Where(o => Declared(o.Method, o.Path, out _) is null).Select(o => $"{o.Method} {o.Path}").ToList();
        undeclared.Should().BeEmpty("a new endpoint needs an expectation in EndpointPermissionTests.Catalog (or the account list here) so the matrix covers it");

        var actual = operations.Select(o => (o.Method, Key: Key(o.Path.Replace("/api/v1/", "", StringComparison.Ordinal)))).ToHashSet();
        var stale = EndpointPermissionTests.Catalog.Select(c => (c.Method, Key: Key(c.Route)))
            .Concat(Account.Select(a => (a.Method, Key: Key(a.Route))))
            .Where(d => !actual.Contains(d)).ToList();
        // SignalR hubs and internal routes are not in OpenAPI; only operations the document knows are compared.
        stale.Where(d => !d.Key.StartsWith("hubs", StringComparison.Ordinal)).Should().BeEmpty("a declaration for an endpoint that no longer exists is dead weight");
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task Guest_is_refused_everywhere_except_on_the_declared_anonymous_endpoints(Operation op)
    {
        using var request = Request(op, token: null);
        var response = await fixture.Client().SendAsync(request);

        if (op.Policy.Contains(EndpointPermissionTests.Anonymous))
        {
            if (!AnonymousButChallenging.Contains(Key(op.Path.Replace("/api/v1/", "", StringComparison.Ordinal)), StringComparer.Ordinal))
            {
                response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized, $"{op} is public");
            }

            response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
        }
        else
        {
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"{op} needs a signed-in user");
        }
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task The_service_identity_cannot_use_human_endpoints_and_only_the_scoped_ones_it_owns(Operation op)
    {
        var serviceScope = op.Policy.FirstOrDefault(p => p.StartsWith("service:", StringComparison.Ordinal));
        using var withBothScopes = Request(op, ai.ServiceToken());
        var response = await ai.Client.SendAsync(withBothScopes);

        if (serviceScope is not null)
        {
            response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized, $"{op} is the service's own endpoint")
                .And.NotBe(HttpStatusCode.Forbidden);

            var other = serviceScope == EndpointPermissionTests.ReadContext ? "ai.submit_proposal" : "ai.read_context";
            using var wrongScope = Request(op, ai.ServiceToken(scopes: other));
            (await ai.Client.SendAsync(wrongScope)).StatusCode.Should().BeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized],
                $"{op} needs the {serviceScope} scope");
        }
        else if (op.Policy.Contains(EndpointPermissionTests.Anonymous))
        {
            response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, $"{op} is public");
        }
        else
        {
            response.StatusCode.Should().BeOneOf([HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden], $"a service token must not work on {op}");
        }
    }

    public static TheoryData<string, Operation> AccountOperationsByRole()
    {
        var data = new TheoryData<string, Operation>();
        foreach (var role in Roles)
        {
            foreach (var (method, path) in OpenApiOperations())
            {
                var policy = Declared(method, path, out var changes);
                if (policy is not null && policy.SequenceEqual([EndpointPermissionTests.Authenticated]) && !changes)
                {
                    data.Add(role, new Operation(method, path, policy, changes));
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AccountOperationsByRole))]
    public async Task Every_role_may_use_the_endpoints_that_only_need_a_signed_in_user(string email, Operation op)
    {
        var token = (await fixture.DemoLoginAsync(email)).AccessToken;
        using var request = Request(op, token);
        var response = await fixture.Client().SendAsync(request);

        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized, $"{email} on {op}").And.NotBe(HttpStatusCode.Forbidden);
    }
}
