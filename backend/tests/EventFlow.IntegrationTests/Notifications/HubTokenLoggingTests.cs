using System.Net;
using System.Text.Json;
using EventFlow.Application.Common;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;

namespace EventFlow.IntegrationTests.Notifications;

/// <summary>
/// The hub accepts the access token in the query string (WebSockets cannot send headers). These tests prove that the
/// token never reaches a log line under the log levels of appsettings.Development.json, the most verbose
/// configuration the API ships. The test host keeps the "Testing" environment (no user-secrets), so the Development
/// levels are read from the file and applied as settings.
/// </summary>
public class HubTokenLoggingTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const string Hub = "/hubs/notifications";

    [Fact]
    public async Task The_development_log_configuration_never_writes_the_hub_access_token()
    {
        var (token, lines) = await RunHubSessionAsync(DevelopmentLogLevels());

        lines.Should().Contain(l => l.Contains(Hub, StringComparison.Ordinal), "the capture must see the hub requests to prove anything");
        AssertNoToken(lines, token);
    }

    [Fact]
    public async Task The_check_detects_a_token_when_request_start_lines_are_logged()
    {
        // Control: without the Development override, ASP.NET's "Request starting" line includes the query string.
        // If this ever stops finding the token, the test above no longer proves anything.
        var levels = DevelopmentLogLevels();
        levels["Serilog:MinimumLevel:Override:Microsoft.AspNetCore.Hosting.Diagnostics"] = "Information";
        var (token, lines) = await RunHubSessionAsync(levels);

        lines.Should().Contain(l => l.Contains(token, StringComparison.Ordinal));
    }

    /// <summary>
    /// One API instance with the given log levels and its own capture: logs in, negotiates with the token in the query
    /// (the browser's Server-Sent Events fallback does this), connects a WebSocket with it, and tries it on a non-hub path.
    /// </summary>
    private async Task<(string Token, IReadOnlyCollection<string> Lines)> RunHubSessionAsync(Dictionary<string, string?> levels)
    {
        var capture = new LogCapture();
        var factory = new DatabaseApiFactory(fixture.Database.AppConnectionString);
        foreach (var (key, value) in levels)
        {
            factory.Settings[key] = value;
        }

        factory.ConfigureServices = services =>
        {
            services.AddSingleton<ILogEventSink>(capture);
            services.AddSingleton<IAccountEmailSender>(fixture.Emails);
        };

        string token;
        await using (factory)
        {
            var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
            token = (await AuthApi.LoginAsync(client, "organizer@eventflow.test", fixture.DemoPassword)).AccessToken;

            (await client.PostAsync(new Uri($"{Hub}/negotiate?negotiateVersion=1&access_token={token}", UriKind.Relative), null))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            await using (var connection = Connection(factory, token))
            {
                await connection.StartAsync();
                await connection.StopAsync();
            }

            (await client.GetAsync(new Uri($"/api/v1/me?access_token={token}", UriKind.Relative)))
                .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        return (token, capture.Lines);
    }

    private static void AssertNoToken(IReadOnlyCollection<string> lines, string token)
    {
        // The signature is the secret part; the header and payload segments could also identify the session.
        var segments = token.Split('.');
        foreach (var line in lines)
        {
            line.Should().NotContain(token);
            foreach (var segment in segments.Where(s => s.Length >= 16).Skip(1))
            {
                line.Should().NotContain(segment, "no part of the access token may be logged");
            }
        }
    }

    /// <summary>The Serilog minimum levels of appsettings.Development.json as configuration keys.</summary>
    private static Dictionary<string, string?> DevelopmentLogLevels()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepoPaths.File("backend", "src", "EventFlow.Api", "appsettings.Development.json")));
        var minimum = document.RootElement.GetProperty("Serilog").GetProperty("MinimumLevel");
        var levels = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Serilog:MinimumLevel:Default"] = minimum.GetProperty("Default").GetString(),
        };
        foreach (var source in minimum.GetProperty("Override").EnumerateObject())
        {
            levels[$"Serilog:MinimumLevel:Override:{source.Name}"] = source.Value.GetString();
        }

        levels.Should().ContainKey("Serilog:MinimumLevel:Override:Microsoft.AspNetCore");
        return levels;
    }

    private static HubConnection Connection(DatabaseApiFactory factory, string token) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, Hub), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.WebSocketFactory = async (context, ct) =>
                {
                    var uri = new Uri($"{context.Uri}{(context.Uri.Query.Length > 0 ? "&" : "?")}access_token={token}");
                    return await factory.Server.CreateWebSocketClient().ConnectAsync(uri, ct);
                };
            })
            .Build();
}
