using System.Collections.Concurrent;
using EventFlow.Infrastructure.Jobs;
using EventFlow.Infrastructure.Notifications;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Notifications;

/// <summary>Helpers for the Phase 09 tests: outbox rows written directly, dispatcher runs and a test e-mail sender.</summary>
public sealed class NotificationKit(AuthFixture fixture)
{
    public AuthFixture Fixture => fixture;

    /// <summary>Another API instance whose e-mail sender is <paramref name="sender"/>.</summary>
    public DatabaseApiFactory FactoryWith(TestEmailSender sender, Action<Dictionary<string, string?>>? settings = null)
    {
        var factory = fixture.CreateFactory(settings);
        var configure = factory.ConfigureServices!;
        factory.ConfigureServices = services =>
        {
            configure(services);
            services.AddSingleton<IEmailSender>(sender);
        };
        return factory;
    }

    /// <summary>Inserts an outbox message as a feature would (due now) and returns its id.</summary>
    public async Task<Guid> AddMessageAsync(string type, string payloadJson)
    {
        var id = Guid.NewGuid();
        await fixture.Database.ExecuteAsync(
            $"INSERT INTO outbox_messages (id, type, payload, occurred_at, next_attempt_at) VALUES ('{id}', '{type}', '{payloadJson}'::jsonb, now(), now())");
        return id;
    }

    public Task<Guid> RegistrationCancelledAsync(Guid userId) =>
        AddMessageAsync("registration.cancelled", $$"""{"eventId":"{{Guid.NewGuid()}}","userId":"{{userId}}","registrationId":"{{Guid.NewGuid()}}"}""");

    public static Task<JobRunSummary> RunDispatcherAsync(WebApplicationFactory<Program> factory, int batchSize = 100) =>
        RunAsync<OutboxDispatcherJob>(factory, batchSize);

    public static async Task<JobRunSummary> RunAsync<TJob>(WebApplicationFactory<Program> factory, int batchSize = 100)
        where TJob : IRecurringJob
    {
        var services = factory.Services;
        var job = services.GetRequiredService<TJob>();
        var run = new JobOptions { BatchSize = batchSize, MaxBatchesPerRun = 1000, Interval = TimeSpan.FromMinutes(1) };
        return await services.GetRequiredService<JobRunner>().RunOnceAsync(job, run, CancellationToken.None);
    }

    public Task<long> CountAsync(string sql) => fixture.Database.ScalarAsync<long>(sql);

    /// <summary>Notification rows written for one outbox message.</summary>
    public Task<long> NotificationsForAsync(Guid messageId) =>
        CountAsync($"SELECT count(*) FROM notifications WHERE data->>'outboxMessageId' = '{messageId}'");

    /// <summary>E-mail messages the dispatcher queued for one outbox message.</summary>
    public Task<long> EmailMessagesForAsync(Guid messageId) =>
        CountAsync($"SELECT count(*) FROM outbox_messages WHERE type = 'notification.email' AND payload->>'sourceMessageId' = '{messageId}'");
}

/// <summary>Records e-mails, or fails while <see cref="Fail"/> is set.</summary>
public sealed class TestEmailSender : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();

    private volatile bool fail;

    public bool Fail { get => fail; set => fail = value; }

    public bool IsConfigured => true;

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (Fail)
        {
            throw new InvalidOperationException("SMTP relay refused the message\nsecond line with detail");
        }

        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}
