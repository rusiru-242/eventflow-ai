namespace EventFlow.Infrastructure.Email;

/// <summary>A send failed for good (attempts used up, or the provider refused it). The message never contains the API key or the mail body.</summary>
public sealed class EmailDeliveryException : Exception
{
    public EmailDeliveryException() { }

    public EmailDeliveryException(string message) : base(message) { }

    public EmailDeliveryException(string message, Exception innerException) : base(message, innerException) { }
}
