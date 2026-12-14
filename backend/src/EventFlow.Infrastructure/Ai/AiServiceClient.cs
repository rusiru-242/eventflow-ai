using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Ai;

/// <summary>A call to the AI service failed. The message is safe to store and show: no URL, body or token.</summary>
public sealed class AiServiceException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The API's only call to the AI service.</summary>
public sealed class AiServiceClient(HttpClient http, ServiceTokens tokens, IOptions<AiServiceOptions> options)
{
    /// <summary>Asks the service to start a run. Repeating the same dispatch id starts nothing twice.</summary>
    public async Task StartRunAsync(AiRunRequest run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(options.Value.BaseUrl.TrimEnd('/') + "/v1/runs"))
        {
            Content = JsonContent.Create(run),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.CreateForAiService());
        request.Headers.Add("Idempotency-Key", run.DispatchId.ToString("N"));
        request.Headers.Add("X-Request-ID", run.CorrelationId);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new AiServiceException($"The AI service refused the run (HTTP {(int)response.StatusCode}).");
            }
        }
        catch (HttpRequestException ex)
        {
            throw new AiServiceException("The AI service could not be reached.", ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiServiceException("The AI service did not answer in time.", ex);
        }
    }
}
