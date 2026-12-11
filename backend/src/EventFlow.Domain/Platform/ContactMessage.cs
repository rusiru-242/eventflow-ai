using EventFlow.Domain.Common;

namespace EventFlow.Domain.Platform;

/// <summary>Table <c>contact_messages</c> (see docs/DATABASE_DESIGN.md).</summary>
public class ContactMessage : Entity
{
    public required string Name { get; set; }
    public required string Email { get; set; }
    public required string Subject { get; set; }
    public required string Message { get; set; }
    public DateTime? HandledAt { get; set; }
    public Guid? HandledBy { get; set; }
}
