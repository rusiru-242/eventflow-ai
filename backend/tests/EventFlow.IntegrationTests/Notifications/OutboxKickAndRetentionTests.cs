using System.Diagnostics;
using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.Infrastructure.Notifications;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace EventFlow.IntegrationTests.Notifications;

/// <summary>Phase 09 A4: a committed outbox write wakes the dispatcher at once; retention keeps at least 7 days.</summary>
public class OutboxKickAndRetentionTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly NotificationKit kit = new(fixture);
    private readonly EventKit events = new(fixture);

    [Fact]
    public async Task A_committed_outbox_write_delivers_without_waiting_for_the_poll()
    {
        var sender = new TestEmailSender();
        // The dispatcher runs on its own here, polling only once an hour: a delivery within seconds comes from the kick.
        await using var factory = kit.FactoryWith(sender, s =>
        {
            s["Jobs:OutboxDispatcher:Enabled"] = "true";
            s["Jobs:OutboxDispatcher:Interval"] = "01:00:00";
            s["Jobs:OutboxDispatcher:InitialDelay"] = "00:00:00";
        });
        var (email, password) = await fixture.CreateConfirmedUserAsync(events.Client, "kick");
        var token = (await AuthApi.LoginAsync(events.Client, email, password)).AccessToken;
        var userId = (await AuthApi.MeAsync(events.Client, token)).Id;
        var (eventId, ticketTypeId) = await events.PublishedEventAsync();
        var registered = await events.RegisterAsync(eventId, ticketTypeId, token);
        registered.StatusCode.Should().Be(HttpStatusCode.Created, await registered.Content.ReadAsStringAsync());
        var registrationId = (await EventKit.JsonAsync(registered))["id"]!.GetValue<Guid>();

        // Start the instance and wait for its start-up run, so that run cannot be what delivers the message below.
        var marker = await kit.RegistrationCancelledAsync(userId);
        var client = fixture.Client(factory);
        var kickToken = (await AuthApi.LoginAsync(client, email, password)).AccessToken; // each test host signs its own tokens
        await WaitUntilAsync(async () => await kit.NotificationsForAsync(marker) == 1, "the start-up run");

        var cancel = await AuthApi.SendAsync(client, HttpMethod.Delete, $"/api/v1/registrations/{registrationId}", null, kickToken);
        cancel.StatusCode.Should().Be(HttpStatusCode.NoContent, await cancel.Content.ReadAsStringAsync());

        await WaitUntilAsync(async () => await kit.CountAsync(
            $"SELECT count(*) FROM notifications WHERE user_id = '{userId}' AND data->>'registrationId' = '{registrationId}'") == 1,
            "the kicked run");
    }

    [Fact]
    public async Task Retention_deletes_only_processed_rows_older_than_the_retention()
    {
        await using var weekly = fixture.CreateFactory(s => s["Notifications:OutboxRetention"] = "7.00:00:00");
        var old = await ProcessedAsync(daysAgo: 31);
        var recent = await ProcessedAsync(daysAgo: 8);
        var fresh = await ProcessedAsync(daysAgo: 6);
        var pending = await kit.AddMessageAsync("registration.cancelled", """{"userId":"00000000-0000-0000-0000-000000000000"}""");
        await fixture.Database.ExecuteAsync(
            $"UPDATE outbox_messages SET occurred_at = now() - interval '60 days', next_attempt_at = now() + interval '1 day' WHERE id = '{pending}'");
        var dead = await kit.AddMessageAsync("mystery.happened", "{}");
        await fixture.Database.ExecuteAsync(
            $"UPDATE outbox_messages SET occurred_at = now() - interval '60 days', attempts = 8 WHERE id = '{dead}'");

        // Default retention: 30 days.
        await NotificationKit.RunAsync<CleanupProcessedOutboxJob>(fixture.Factory, batchSize: 1);
        (await ExistsAsync(old)).Should().BeFalse();
        (await ExistsAsync(recent)).Should().BeTrue();
        (await ExistsAsync(fresh)).Should().BeTrue();

        // The shortest allowed retention, 7 days, still keeps a week of processed rows.
        await NotificationKit.RunAsync<CleanupProcessedOutboxJob>(weekly);
        (await ExistsAsync(recent)).Should().BeFalse();
        (await ExistsAsync(fresh)).Should().BeTrue("rows younger than 7 days are always kept");
        (await ExistsAsync(pending)).Should().BeTrue("unprocessed rows are never deleted");
        (await ExistsAsync(dead)).Should().BeTrue("dead letters are kept for an operator");
    }

    [Fact]
    public async Task A_retention_below_7_days_stops_the_API_from_starting()
    {
        await using var factory = fixture.CreateFactory(s => s["Notifications:OutboxRetention"] = "6.00:00:00");
        var start = () => factory.Services.GetService(typeof(IOptions<NotificationOptions>));
        start.Should().Throw<OptionsValidationException>().WithMessage("*OutboxRetention*7 days*");
    }

    private async Task<Guid> ProcessedAsync(int daysAgo)
    {
        var id = await kit.AddMessageAsync("registration.cancelled", """{"userId":"00000000-0000-0000-0000-000000000000"}""");
        await fixture.Database.ExecuteAsync(
            $"UPDATE outbox_messages SET occurred_at = now() - interval '{daysAgo} days', processed_at = now() - interval '{daysAgo} days' WHERE id = '{id}'");
        return id;
    }

    private async Task<bool> ExistsAsync(Guid id) => await kit.CountAsync($"SELECT count(*) FROM outbox_messages WHERE id = '{id}'") == 1;

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!await condition())
        {
            clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15), $"waiting for {what}");
            await Task.Delay(100);
        }
    }
}
