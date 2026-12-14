using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using EventFlow.Infrastructure.Notifications;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Notifications;

/// <summary>Phase 12: push registrations (/me/devices) and the dispatcher's fan-out to the push sender.</summary>
public class DevicePushTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly EventKit events = new(fixture);
    private readonly NotificationKit kit = new(fixture);

    private static string NewToken() => "fcm-" + Guid.NewGuid().ToString("N");

    private sealed class TestPushSender : IPushSender
    {
        public ConcurrentQueue<PushMessage> Sent { get; } = new();
        public PushResult Result { get; set; } = PushResult.Sent;
        public bool IsConfigured => true;

        public Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken)
        {
            Sent.Enqueue(message);
            return Task.FromResult(Result);
        }
    }

    private DatabaseApiFactory Factory(TestPushSender push, Action<Dictionary<string, string?>>? settings = null)
    {
        var factory = kit.FactoryWith(new TestEmailSender(), settings);
        var configure = factory.ConfigureServices!;
        factory.ConfigureServices = services =>
        {
            configure(services);
            services.AddSingleton<IPushSender>(push);
        };
        return factory;
    }

    private async Task<Guid> RegisterAsync(string accessToken, string deviceToken, string platform = "android")
    {
        var response = await AuthApi.PostAsync(events.Client, "/api/v1/me/devices", new { platform, token = deviceToken }, accessToken);
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        body.Should().NotContain(deviceToken, "the provider token is never returned");
        return JsonDocument.Parse(body).RootElement.GetProperty("id").GetGuid();
    }

    private Task<long> ActiveAsync(Guid userId) =>
        kit.CountAsync($"SELECT count(*) FROM device_tokens WHERE user_id = '{userId}' AND revoked_at IS NULL");

    private async Task DispatchAsync(DatabaseApiFactory factory)
    {
        await NotificationKit.RunDispatcherAsync(factory); // notifications and push messages
        await NotificationKit.RunDispatcherAsync(factory); // the pushes themselves
    }

    [Fact]
    public async Task Registering_is_idempotent_and_owned_and_the_token_is_never_audited_or_logged()
    {
        var owner = await events.NewUserAsync("device");
        var other = await events.NewUserAsync("device");
        var token = NewToken();

        var id = await RegisterAsync(owner.Token, token);
        (await RegisterAsync(owner.Token, token)).Should().Be(id);
        (await ActiveAsync(owner.Id)).Should().Be(1);

        var mine = await EventKit.JsonAsync(await AuthApi.GetAsync(events.Client, "/api/v1/me/devices", owner.Token));
        mine.AsArray().Should().ContainSingle();
        mine[0]!["currentSession"]!.GetValue<bool>().Should().BeTrue();
        mine.ToJsonString().Should().NotContain(token);

        (await AuthApi.SendAsync(events.Client, HttpMethod.Delete, $"/api/v1/me/devices/{id}", null, other.Token))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "another user's device does not exist for the caller");
        (await AuthApi.SendAsync(events.Client, HttpMethod.Delete, $"/api/v1/me/devices/{id}", null, owner.Token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ActiveAsync(owner.Id)).Should().Be(0);
        (await kit.CountAsync($"SELECT count(*) FROM device_tokens WHERE id = '{id}' AND token IS NULL")).Should().Be(1, "a revoked token is forgotten");

        (await kit.CountAsync($"SELECT count(*) FROM audit_logs WHERE entity_id = '{id}' AND action IN ('device.registered', 'device.revoked')"))
            .Should().Be(2);
        (await kit.CountAsync($"SELECT count(*) FROM audit_logs WHERE changes::text LIKE '%{token}%'")).Should().Be(0);
        fixture.Logs.Lines.Should().NotBeEmpty().And.NotContain(l => l.Contains(token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_token_moves_to_the_account_that_registers_it_last()
    {
        var first = await events.NewUserAsync("shared");
        var second = await events.NewUserAsync("shared");
        var token = NewToken();

        await RegisterAsync(first.Token, token);
        await RegisterAsync(second.Token, token);

        (await ActiveAsync(first.Id)).Should().Be(0);
        (await ActiveAsync(second.Id)).Should().Be(1);
    }

    [Theory]
    [InlineData("web", "abc")]
    [InlineData("android", "")]
    [InlineData("android", "with space")]
    public async Task Invalid_registrations_are_400(string platform, string token)
    {
        var user = await events.NewUserAsync("invalid");

        var response = await AuthApi.PostAsync(events.Client, "/api/v1/me/devices", new { platform, token }, user.Token);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Registration_is_rate_limited()
    {
        await using var factory = fixture.CreateFactory(s => s["RateLimiting:DeviceChangesPerMinute"] = "2");
        var client = fixture.Client(factory);
        var (email, password) = await fixture.CreateConfirmedUserAsync(events.Client, "limited");
        var token = (await AuthApi.LoginAsync(client, email, password)).AccessToken;
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await AuthApi.PostAsync(client, "/api/v1/me/devices", new { platform = "android", token = NewToken() }, token)).StatusCode);
        }

        statuses.Should().Equal(HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData("logout")]
    [InlineData("logout-all")]
    [InlineData("change-password")]
    [InlineData("reuse")]
    public async Task Ending_a_session_revokes_its_devices(string how)
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(events.Client, "session");
        var phone = await AuthApi.LoginAsync(events.Client, email, password);
        var tablet = await AuthApi.LoginAsync(events.Client, email, password);
        var id = (await AuthApi.MeAsync(events.Client, phone.AccessToken)).Id;
        await RegisterAsync(phone.AccessToken, NewToken());
        await RegisterAsync(tablet.AccessToken, NewToken());

        var response = how switch
        {
            "logout" => await AuthApi.PostAsync(events.Client, "/api/v1/auth/logout", new { refreshToken = phone.RefreshToken }, phone.AccessToken, mobile: true),
            "logout-all" => await AuthApi.PostAsync(events.Client, "/api/v1/auth/logout-all", null, phone.AccessToken, mobile: true),
            "change-password" => await AuthApi.PostAsync(events.Client, "/api/v1/me/change-password",
                new { currentPassword = password, newPassword = password + "x1!" }, phone.AccessToken, mobile: true),
            _ => await ReuseAsync(phone.RefreshToken!),
        };

        ((int)response.StatusCode).Should().BeOneOf(204, 401);
        // Signing out or a stolen token ends one session; the others end every session.
        (await ActiveAsync(id)).Should().Be(how is "logout" or "reuse" ? 1 : 0);

        async Task<HttpResponseMessage> ReuseAsync(string refreshToken)
        {
            (await AuthApi.RefreshMobileAsync(events.Client, refreshToken)).EnsureSuccessStatusCode();
            return await AuthApi.RefreshMobileAsync(events.Client, refreshToken);
        }
    }

    [Fact]
    public async Task The_dispatcher_pushes_to_each_device_and_respects_the_push_preference()
    {
        var push = new TestPushSender();
        await using var factory = Factory(push);
        var user = await events.NewUserAsync("push");
        var (one, two) = (NewToken(), NewToken());
        await RegisterAsync(user.Token, one);
        await RegisterAsync(user.Token, two, "ios");

        await kit.RegistrationCancelledAsync(user.Id);
        await DispatchAsync(factory);

        var mine = push.Sent.Where(m => m.DeviceToken == one || m.DeviceToken == two).ToList();
        mine.Select(m => m.DeviceToken).Should().BeEquivalentTo([one, two]);
        var notificationId = await fixture.Database.ScalarAsync<Guid>($"SELECT id FROM notifications WHERE user_id = '{user.Id}'");
        mine.Should().OnlyContain(m => m.NotificationId == notificationId && m.Type == "registration.cancelled");
        mine[0].ToString().Should().NotContain(mine[0].DeviceToken);
        (await kit.CountAsync($"SELECT count(*) FROM outbox_messages WHERE payload::text LIKE '%{one}%'")).Should().Be(0);

        (await AuthApi.SendAsync(events.Client, HttpMethod.Put, "/api/v1/me/notification-preferences",
            new { items = new[] { new { channel = "Push", type = "*", enabled = false } } }, user.Token)).EnsureSuccessStatusCode();
        var before = push.Sent.Count;
        await kit.RegistrationCancelledAsync(user.Id);
        await DispatchAsync(factory);
        push.Sent.Count.Should().Be(before);
    }

    [Fact]
    public async Task A_token_the_provider_rejects_is_revoked_and_a_signed_out_phone_gets_nothing()
    {
        var push = new TestPushSender { Result = PushResult.InvalidToken };
        await using var factory = Factory(push);
        var user = await events.NewUserAsync("gone");
        await RegisterAsync(user.Token, NewToken());

        await kit.RegistrationCancelledAsync(user.Id);
        await DispatchAsync(factory);
        (await ActiveAsync(user.Id)).Should().Be(0);

        var before = push.Sent.Count;
        await kit.RegistrationCancelledAsync(user.Id);
        await DispatchAsync(factory);
        push.Sent.Count.Should().Be(before);
    }
}
