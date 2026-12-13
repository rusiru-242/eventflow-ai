using System.Net;
using EventFlow.Infrastructure.Notifications;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Notifications;

/// <summary>Phase 09 A4: the outbox dispatcher (exactly once, retries, dead letters, preferences, never deleting).</summary>
public class OutboxDispatcherTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly NotificationKit kit = new(fixture);
    private readonly EventKit events = new(fixture);

    [Fact]
    public async Task Two_instances_in_parallel_process_each_message_exactly_once_and_delete_nothing()
    {
        var sender = new TestEmailSender();
        await using var first = kit.FactoryWith(sender);
        await using var second = kit.FactoryWith(sender);
        var user = await events.NewUserAsync("outbox");

        var all = new List<Guid>();
        for (var round = 0; round < 3; round++)
        {
            var ids = new List<Guid>();
            for (var i = 0; i < 40; i++)
            {
                ids.Add(await kit.RegistrationCancelledAsync(user.Id));
            }

            all.AddRange(ids);
            await Task.WhenAll(
                NotificationKit.RunDispatcherAsync(first, batchSize: 5), NotificationKit.RunDispatcherAsync(second, batchSize: 5),
                NotificationKit.RunDispatcherAsync(first, batchSize: 5), NotificationKit.RunDispatcherAsync(second, batchSize: 5));
            // The e-mail messages written in the run above are delivered by the next run.
            await Task.WhenAll(NotificationKit.RunDispatcherAsync(first, batchSize: 5), NotificationKit.RunDispatcherAsync(second, batchSize: 5));

            foreach (var id in ids)
            {
                (await kit.NotificationsForAsync(id)).Should().Be(1, $"round {round}: one in-app row per message");
                (await kit.EmailMessagesForAsync(id)).Should().Be(1, $"round {round}: one e-mail message per message");
            }
        }

        var list = string.Join(",", all.Select(id => $"'{id}'"));
        (await kit.CountAsync($"SELECT count(*) FROM outbox_messages WHERE id IN ({list}) AND processed_at IS NOT NULL"))
            .Should().Be(all.Count, "every message is processed and still there: the dispatcher never deletes rows");
        (await kit.CountAsync($"SELECT count(*) FROM outbox_messages WHERE type = 'notification.email' AND payload->>'sourceMessageId' IN ({list}) AND processed_at IS NOT NULL"))
            .Should().Be(all.Count);
        sender.Sent.Count(m => m.To == user.Email).Should().Be(all.Count, "each e-mail is sent once");
        (await kit.CountAsync($"SELECT count(*) FROM notifications WHERE user_id = '{user.Id}'")).Should().Be(all.Count);
    }

    [Fact]
    public async Task A_failing_message_is_retried_with_backoff_then_dead_lettered()
    {
        var sender = new TestEmailSender { Fail = true };
        await using var factory = kit.FactoryWith(sender, s =>
        {
            s["Notifications:MaxAttempts"] = "3";
            s["Notifications:RetryBaseDelay"] = "00:00:30";
            s["Notifications:RetryMaxDelay"] = "00:10:00";
        });
        var user = await events.NewUserAsync("retry");
        var id = await kit.AddMessageAsync("notification.email",
            $$"""{"userId":"{{user.Id}}","notificationType":"registration.cancelled","title":"Hello","body":"Body","link":"/app/registrations"}""");

        await NotificationKit.RunDispatcherAsync(factory);
        (await AttemptsAsync(id)).Should().Be(1);
        (await DelaySecondsAsync(id)).Should().BeInRange(25, 35, "the first retry waits the base delay");
        var error = await fixture.Database.ScalarAsync<string>($"SELECT last_error FROM outbox_messages WHERE id = '{id}'");
        error.Should().StartWith("InvalidOperationException: SMTP relay refused the message").And.NotContain("\n");

        await NotificationKit.RunDispatcherAsync(factory);
        (await AttemptsAsync(id)).Should().Be(1, "not due yet");

        await DueNowAsync(id);
        await NotificationKit.RunDispatcherAsync(factory);
        (await AttemptsAsync(id)).Should().Be(2);
        (await DelaySecondsAsync(id)).Should().BeInRange(55, 65, "the delay doubles");

        await DueNowAsync(id);
        await NotificationKit.RunDispatcherAsync(factory);
        (await AttemptsAsync(id)).Should().Be(3);

        await DueNowAsync(id);
        sender.Fail = false;
        await NotificationKit.RunDispatcherAsync(factory);
        (await AttemptsAsync(id)).Should().Be(3, "max attempts reached: a dead letter is not claimed again");
        (await kit.CountAsync($"SELECT count(*) FROM outbox_messages WHERE id = '{id}' AND processed_at IS NULL")).Should().Be(1);
        sender.Sent.Should().BeEmpty();
        fixture.Logs.Lines.Should().Contain(l => l.Contains("dead-letter", StringComparison.Ordinal));

        var health = await fixture.Client(factory).GetAsync(new Uri("/health", UriKind.Relative));
        health.StatusCode.Should().Be(HttpStatusCode.OK, "a dead letter degrades the API, it does not take it down");
        (await health.Content.ReadAsStringAsync()).Should().Contain("Degraded");
    }

    [Fact]
    public async Task An_unknown_type_is_marked_failed_at_once_and_kept()
    {
        var id = await kit.AddMessageAsync("mystery.happened", """{"anything":1}""");
        await NotificationKit.RunDispatcherAsync(fixture.Factory);

        (await AttemptsAsync(id)).Should().Be(new NotificationOptions().MaxAttempts);
        (await fixture.Database.ScalarAsync<string>($"SELECT last_error FROM outbox_messages WHERE id = '{id}'"))
            .Should().Be("Unknown outbox message type 'mystery.happened': no handler.");
        (await kit.CountAsync($"SELECT count(*) FROM outbox_messages WHERE id = '{id}' AND processed_at IS NULL")).Should().Be(1);
        (await kit.NotificationsForAsync(id)).Should().Be(0);
    }

    [Fact]
    public async Task Preferences_are_applied_per_channel()
    {
        var sender = new TestEmailSender();
        await using var factory = kit.FactoryWith(sender);
        var noEmail = await events.NewUserAsync("noemail");
        var noInApp = await events.NewUserAsync("noinapp");
        var defaults = await events.NewUserAsync("defaults");

        (await AuthApi.SendAsync(events.Client, HttpMethod.Put, "/api/v1/me/notification-preferences",
            new { items = new[] { new { channel = "Email", type = "registration.cancelled", enabled = false } } }, noEmail.Token))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthApi.SendAsync(events.Client, HttpMethod.Put, "/api/v1/me/notification-preferences",
            new { items = new[] { new { channel = "InApp", type = "*", enabled = false } } }, noInApp.Token))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var a = await kit.RegistrationCancelledAsync(noEmail.Id);
        var b = await kit.RegistrationCancelledAsync(noInApp.Id);
        var c = await kit.RegistrationCancelledAsync(defaults.Id);
        await NotificationKit.RunDispatcherAsync(factory);
        await NotificationKit.RunDispatcherAsync(factory);

        (await kit.NotificationsForAsync(a)).Should().Be(1);
        (await kit.EmailMessagesForAsync(a)).Should().Be(0, "e-mail is off for this type");
        (await kit.NotificationsForAsync(b)).Should().Be(0, "in-app is off for every type (wildcard)");
        (await kit.EmailMessagesForAsync(b)).Should().Be(1);
        (await kit.NotificationsForAsync(c)).Should().Be(1);
        (await kit.EmailMessagesForAsync(c)).Should().Be(1, "registrations e-mail by default");

        sender.Sent.Select(m => m.To).Should().BeEquivalentTo([noInApp.Email, defaults.Email]);
        var mail = sender.Sent.Single(m => m.To == defaults.Email);
        mail.Subject.Should().StartWith("Registration cancelled");
        mail.Text.Should().Contain("/app/registrations");
        mail.Html.Should().Contain("/app/registrations");
    }

    private Task<int> AttemptsAsync(Guid id) => fixture.Database.ScalarAsync<int>($"SELECT attempts FROM outbox_messages WHERE id = '{id}'");

    private Task<double> DelaySecondsAsync(Guid id) =>
        fixture.Database.ScalarAsync<double>($"SELECT extract(epoch FROM next_attempt_at - now())::float8 FROM outbox_messages WHERE id = '{id}'");

    private Task<int> DueNowAsync(Guid id) =>
        fixture.Database.ExecuteAsync($"UPDATE outbox_messages SET next_attempt_at = now() WHERE id = '{id}'");
}
