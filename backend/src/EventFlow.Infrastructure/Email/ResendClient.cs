using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using EventFlow.Infrastructure.Notifications;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Email;

/// <summary>
/// Sends one e-mail through the Resend HTTP API (<c>POST /emails</c>). Each attempt has its own timeout; timeouts, network errors,
/// 429 and 5xx are retried with exponential backoff (honouring <c>Retry-After</c>, capped); any other 4xx (unverified domain, bad
/// address, bad key) fails at once. One <c>Idempotency-Key</c> per send, so a retry after a lost response cannot deliver twice.
/// The API key travels only in the Authorization header: it is never logged, and failure messages carry the status code only.
/// </summary>
public sealed partial class ResendClient(HttpClient http, IOptions<EmailOptions> options, ILogger<ResendClient> logger, EmailStatus status)
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            throw new EmailDeliveryException("E-mail delivery is disabled: RESEND_API_KEY or EMAIL_FROM_ADDRESS is not set.");
        }

        var idempotencyKey = Guid.NewGuid().ToString("N");
        var from = string.IsNullOrWhiteSpace(settings.FromName) ? settings.FromAddress : $"{SanitizeName(settings.FromName)} <{settings.FromAddress}>";
        var body = new { from, to = new[] { message.To }, subject = message.Subject, html = message.Html, text = message.Text };

        for (var attempt = 1; ; attempt++)
        {
            TimeSpan? retryAfter = null;
            string failure;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "emails") { Content = JsonContent.Create(body) };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
                request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(settings.Timeout);
                using var response = await http.SendAsync(request, timeout.Token);
                if (response.IsSuccessStatusCode)
                {
                    status.RecordSent();
                    return;
                }

                var code = (int)response.StatusCode;
                if (code != 429 && code < 500)
                {
                    status.RecordFailed();
                    throw new EmailDeliveryException($"The e-mail provider refused the message (HTTP {code}). Check the sender domain, the API key and the address.");
                }

                retryAfter = RetryAfterOf(response);
                failure = $"HTTP {code}";
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                failure = "timeout";
            }
            catch (HttpRequestException ex)
            {
                failure = ex.InnerException?.GetType().Name ?? "network error";
            }

            if (attempt >= settings.MaxAttempts)
            {
                status.RecordFailed();
                throw new EmailDeliveryException($"The e-mail provider could not be reached after {attempt} attempts (last: {failure}).");
            }

            var delay = retryAfter ?? TimeSpan.FromTicks(settings.RetryBaseDelay.Ticks * (1L << (attempt - 1)));
            delay = delay > settings.RetryMaxDelay ? settings.RetryMaxDelay : delay;
            LogRetry(logger, attempt, failure, delay.TotalSeconds);
            await Task.Delay(delay, cancellationToken);
        }
    }

    /// <summary>The display name goes into a header-like field: no angle brackets, quotes or line breaks.</summary>
    private static string SanitizeName(string name) =>
        new([.. name.Where(c => !char.IsControl(c) && c is not ('<' or '>' or '"' or ','))]);

    private static TimeSpan? RetryAfterOf(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta)
        {
            return delta;
        }

        return response.Headers.TryGetValues("Retry-After", out var values) && double.TryParse(values.FirstOrDefault(), CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "E-mail attempt {Attempt} failed ({Failure}); retrying in {DelaySeconds:F1} s")]
    private static partial void LogRetry(ILogger logger, int attempt, string failure, double delaySeconds);
}
