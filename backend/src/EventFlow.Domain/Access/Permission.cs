using EventFlow.Domain.Common;

namespace EventFlow.Domain.Access;

/// <summary>Table <c>permissions</c> (see docs/DATABASE_DESIGN.md).</summary>
public class Permission : AggregateEntity
{
    public required string Code { get; set; }
    public required string Module { get; set; }
    public required string Description { get; set; }
}
