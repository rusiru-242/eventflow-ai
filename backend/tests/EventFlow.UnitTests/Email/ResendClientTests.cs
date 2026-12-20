using System.Net;
using System.Text.Json;
using EventFlow.Infrastructure.Email;
using EventFlow.Infrastructure.Notifications;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.UnitTests.Email;

public sealed class ResendClientTests
{
    private const string Key = "re_test_SECRET_key_0123456789";

    private static EmailOptions Options(int attempts = 3) => new()
    {
        ApiKey = Key,
        FromAddress = "no-reply@example.org",
        FromName = "EventFlow AI",
        MaxAttempts = attempts,
        RetryBaseDelay = TimeSpan.Zero,
        RetryMaxDelay = TimeSpan.Zero,
        Timeout = TimeSpan.FromSeconds(2),
    };

    private static EmailMessage Mail() => new("guest@example.com", "Hello", "plain", "<p>html</p>");

    private sealed class Fake(params Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] steps) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request, body));
            var step = steps[Math.Min(Calls.Count, steps.Length) - 1];
            return await step(request, cancellationToken);
        }
    }

    private sealed class Capture : ILogger<ResendClient>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + exception);
    }

    private static (ResendClient Client, EmailStatus Status, Capture Log) Create(Fake handler, EmailOptions options)
    {
        var status = new EmailStatus();
        var log = new Capture();
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.resend.test/") };
        return (new ResendClient(http, Microsoft.Extensions.Options.Options.Create(options), log, status), status, log);
    }

    private static Task<HttpResponseMessage> Respond(HttpStatusCode code, string? retryAfter = null)
    {
        var response = new HttpResponseMessage(code) { Content = new StringContent("{}") };
        if (retryAfter is not null)
        {
            response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        }

        return Task.FromResult(response);
    }

    [Fact]
    public async Task A_send_posts_the_message_with_the_bearer_key_and_an_idempotency_key()
    {
        var handler = new Fake((_, _) => Respond(HttpStatusCode.OK));
        var (client, status, _) = Create(handler, Options());

        await client.SendAsync(Mail(), CancellationToken.None);

        var (request, body) = handler.Calls.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/emails");
        request.Headers.Authorization!.Scheme.Should().Be("Bearer");
        request.Headers.Authorization.Parameter.Should().Be(Key);
        request.Headers.GetValues("Idempotency-Key").Should().ContainSingle();
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("from").GetString().Should().Be("EventFlow AI <no-reply@example.org>");
        json.RootElement.GetProperty("to")[0].GetString().Should().Be("guest@example.com");
        json.RootElement.GetProperty("subject").GetString().Should().Be("Hello");
        json.RootElement.GetProperty("html").GetString().Should().Be("<p>html</p>");
        json.RootElement.GetProperty("text").GetString().Should().Be("plain");
        status.Sent.Should().Be(1);
    }

    [Fact]
    public async Task Server_errors_and_429_are_retried_with_the_same_idempotency_key()
    {
        var handler = new Fake((_, _) => Respond(HttpStatusCode.InternalServerError), (_, _) => Respond(HttpStatusCode.TooManyRequests, "0"), (_, _) => Respond(HttpStatusCode.OK));
        var (client, status, _) = Create(handler, Options());

        await client.SendAsync(Mail(), CancellationToken.None);

        handler.Calls.Should().HaveCount(3);
        handler.Calls.Select(c => c.Request.Headers.GetValues("Idempotency-Key").Single()).Distinct().Should().ContainSingle();
        status.Sent.Should().Be(1);
        status.Failed.Should().Be(0);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task A_refusal_is_not_retried_and_the_message_does_not_contain_the_key(HttpStatusCode code)
    {
        var handler = new Fake((_, _) => Respond(code));
        var (client, status, log) = Create(handler, Options());

        var act = () => client.SendAsync(Mail(), CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<EmailDeliveryException>()).Which;
        thrown.Message.Should().Contain(((int)code).ToString(System.Globalization.CultureInfo.InvariantCulture)).And.NotContain(Key);
        handler.Calls.Should().ContainSingle();
        status.Failed.Should().Be(1);
        log.Lines.Should().NotContain(l => l.Contains(Key, StringComparison.Ordinal));
    }

    [Fact]
    public async Task When_every_attempt_fails_the_send_fails_without_leaking_the_key()
    {
        var handler = new Fake((_, _) => Respond(HttpStatusCode.BadGateway));
        var (client, status, log) = Create(handler, Options(attempts: 3));

        var act = () => client.SendAsync(Mail(), CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<EmailDeliveryException>()).Which;
        thrown.Message.Should().Contain("3 attempts").And.NotContain(Key);
        handler.Calls.Should().HaveCount(3);
        status.Failed.Should().Be(1);
        log.Lines.Should().NotContain(l => l.Contains(Key, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_network_error_and_a_timeout_are_retried()
    {
        var handler = new Fake(
            (_, _) => throw new HttpRequestException("connection refused"),
            async (_, ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            },
            (_, _) => Respond(HttpStatusCode.OK));
        var options = Options();
        options.Timeout = TimeSpan.FromMilliseconds(1100);
        var (client, status, _) = Create(handler, options);

        await client.SendAsync(Mail(), CancellationToken.None);

        handler.Calls.Should().HaveCount(3);
        status.Sent.Should().Be(1);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_swallowed_as_a_retry()
    {
        var handler = new Fake((_, _) => Respond(HttpStatusCode.OK));
        var (client, _, _) = Create(handler, Options());
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = () => client.SendAsync(Mail(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Without_configuration_nothing_is_sent()
    {
        var handler = new Fake((_, _) => Respond(HttpStatusCode.OK));
        var (client, _, _) = Create(handler, new EmailOptions());

        var act = () => client.SendAsync(Mail(), CancellationToken.None);

        await act.Should().ThrowAsync<EmailDeliveryException>().WithMessage("*disabled*");
        handler.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task The_display_name_cannot_inject_header_syntax()
    {
        var handler = new Fake((_, _) => Respond(HttpStatusCode.OK));
        var options = Options();
        options.FromName = "Evil\r\nBcc: x@y.z <script>";
        var (client, _, _) = Create(handler, options);

        await client.SendAsync(Mail(), CancellationToken.None);

        using var json = JsonDocument.Parse(handler.Calls[0].Body);
        var from = json.RootElement.GetProperty("from").GetString()!;
        from.Should().NotContain("\r").And.NotContain("\n").And.EndWith("<no-reply@example.org>");
        from.Count(c => c == '<').Should().Be(1);
    }

    [Theory]
    [InlineData("", "", true)]
    [InlineData("key", "", false)]
    [InlineData("", "no-reply@example.org", false)]
    [InlineData("key", "no-reply@example.org", true)]
    [InlineData("key", "not an address", false)]
    [InlineData("key", "Name <a@b.c>", false)]
    public void Options_are_valid_when_both_or_neither_of_key_and_sender_are_set(string key, string from, bool valid)
    {
        var options = new EmailOptions { ApiKey = key, FromAddress = from };

        (options.Validate() is null).Should().Be(valid);
        options.IsConfigured.Should().Be(key.Length > 0 && from.Length > 0);
    }

    [Fact]
    public void A_non_https_base_url_is_refused_except_for_loopback()
    {
        new EmailOptions { ApiKey = "k", FromAddress = "a@b.c", BaseUrl = "http://api.resend.com" }.Validate().Should().NotBeNull();
        new EmailOptions { ApiKey = "k", FromAddress = "a@b.c", BaseUrl = "http://localhost:9999" }.Validate().Should().BeNull();
    }

    [Fact]
    public async Task The_account_sender_queues_without_waiting_and_the_worker_sends()
    {
        var handler = new Fake((_, _) => Respond(HttpStatusCode.OK));
        var (client, status, _) = Create(handler, Options());
        var queue = new AccountEmailQueue(status);
        var links = Microsoft.Extensions.Options.Options.Create(new EventFlow.Infrastructure.Auth.AppLinkOptions { PublicWebUrl = "https://app.example.org" });
        var sender = new ResendAccountEmailSender(queue, links);
        using var worker = new AccountEmailWorker(queue, client, Microsoft.Extensions.Logging.Abstractions.NullLogger<AccountEmailWorker>.Instance);

        await sender.SendConfirmationLinkAsync("new@example.com", new Uri("https://app.example.org/confirm-email?userId=1&token=abc"));
        handler.Calls.Should().BeEmpty("the request that triggers the mail does not wait for the provider");
        await worker.StartAsync(CancellationToken.None);
        for (var i = 0; i < 100 && handler.Calls.Count == 0; i++)
        {
            await Task.Delay(20);
        }

        await worker.StopAsync(CancellationToken.None);
        var (_, body) = handler.Calls.Should().ContainSingle().Subject;
        body.Should().Contain("new@example.com").And.Contain("confirm-email").And.Contain("https://app.example.org");
    }

    [Fact]
    public async Task A_failing_account_mail_is_counted_and_the_worker_keeps_running()
    {
        var handler = new Fake((_, _) => Respond(HttpStatusCode.Forbidden));
        var (client, status, _) = Create(handler, Options());
        var queue = new AccountEmailQueue(status);
        using var worker = new AccountEmailWorker(queue, client, Microsoft.Extensions.Logging.Abstractions.NullLogger<AccountEmailWorker>.Instance);
        await worker.StartAsync(CancellationToken.None);

        queue.TryEnqueue(Mail());
        queue.TryEnqueue(Mail());
        for (var i = 0; i < 100 && status.Failed < 2; i++)
        {
            await Task.Delay(20);
        }

        await worker.StopAsync(CancellationToken.None);
        status.Failed.Should().Be(2);
    }
}
