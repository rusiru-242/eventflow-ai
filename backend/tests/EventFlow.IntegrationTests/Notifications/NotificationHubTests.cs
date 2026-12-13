using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace EventFlow.IntegrationTests.Notifications;

/// <summary>Phase 09 A4: the SignalR hub authenticates and delivers each user's notifications to that user only.</summary>
public class NotificationHubTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const string Hub = "/hubs/notifications";
    private readonly NotificationKit kit = new(fixture);
    private readonly EventKit events = new(fixture);

    [Fact]
    public async Task A_connection_without_a_valid_token_is_rejected()
    {
        var client = events.Client;
        (await client.PostAsync(new Uri($"{Hub}/negotiate?negotiateVersion=1", UriKind.Relative), null))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsync(new Uri($"{Hub}/negotiate?negotiateVersion=1&access_token=not-a-token", UriKind.Relative), null))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await using var anonymous = Connection(token: null);
        var connect = () => anonymous.StartAsync();
        await connect.Should().ThrowAsync<Exception>();

        var user = await events.NewUserAsync("hub");
        (await client.PostAsync(new Uri($"{Hub}/negotiate?negotiateVersion=1&access_token={user.Token}", UriKind.Relative), null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_query_string_token_is_accepted_only_on_the_hub_path()
    {
        var user = await events.NewUserAsync("query");
        (await events.Client.GetAsync(new Uri($"/api/v1/me?access_token={user.Token}", UriKind.Relative)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized, "a token in a URL ends up in logs; only WebSockets need it");
    }

    [Fact]
    public async Task Each_user_receives_only_their_own_notifications()
    {
        var alice = await events.NewUserAsync("alice");
        var bob = await events.NewUserAsync("bob");
        var aliceEvents = new ConcurrentQueue<(string Name, JsonElement Body)>();
        var bobEvents = new ConcurrentQueue<(string Name, JsonElement Body)>();
        await using var aliceHub = Listen(Connection(alice.Token), aliceEvents);
        await using var bobHub = Listen(Connection(bob.Token), bobEvents);
        await aliceHub.StartAsync();
        await bobHub.StartAsync();

        var message = await kit.RegistrationCancelledAsync(alice.Id);
        await NotificationKit.RunDispatcherAsync(fixture.Factory);

        await WaitUntilAsync(() => aliceEvents.Count >= 2);
        var created = aliceEvents.Single(e => e.Name == "notificationCreated").Body;
        created.GetProperty("type").GetString().Should().Be("registration.cancelled");
        created.GetProperty("link").GetString().Should().Be("/app/registrations");
        created.GetProperty("data").GetProperty("outboxMessageId").GetString().Should().Be(message.ToString());
        aliceEvents.Single(e => e.Name == "unreadCountChanged").Body.GetProperty("unread").GetInt32().Should().Be(1);

        // Reading it pushes the new count to the reader only.
        var id = created.GetProperty("id").GetGuid();
        (await AuthApi.PostAsync(events.Client, $"/api/v1/notifications/{id}/read", new { }, alice.Token))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        await WaitUntilAsync(() => aliceEvents.Count >= 3);
        aliceEvents.Last().Body.GetProperty("unread").GetInt32().Should().Be(0);

        await Task.Delay(500);
        bobEvents.Should().BeEmpty("Bob's connection is in Bob's group only");
    }

    private HubConnection Connection(string? token) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(fixture.Factory.Server.BaseAddress, Hub), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                // As the browser does: WebSockets cannot send headers, so the token goes in the query string.
                options.WebSocketFactory = async (context, ct) =>
                {
                    var uri = token is null ? context.Uri : new Uri($"{context.Uri}{(context.Uri.Query.Length > 0 ? "&" : "?")}access_token={token}");
                    return await fixture.Factory.Server.CreateWebSocketClient().ConnectAsync(uri, ct);
                };
            })
            .Build();

    private static HubConnection Listen(HubConnection connection, ConcurrentQueue<(string, JsonElement)> received)
    {
        connection.On<JsonElement>("notificationCreated", body => received.Enqueue(("notificationCreated", body)));
        connection.On<JsonElement>("unreadCountChanged", body => received.Enqueue(("unreadCountChanged", body)));
        return connection;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
            await Task.Delay(50);
        }
    }
}
