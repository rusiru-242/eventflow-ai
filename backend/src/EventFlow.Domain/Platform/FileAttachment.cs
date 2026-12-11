using EventFlow.Domain.Common;

namespace EventFlow.Domain.Platform;

/// <summary>Table <c>file_attachments</c> (see docs/DATABASE_DESIGN.md).</summary>
public class FileAttachment : Entity
{
    public Guid OwnerId { get; set; }
    public required string EntityType { get; set; }
    public Guid EntityId { get; set; }
    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public required string StorageKey { get; set; }
}
