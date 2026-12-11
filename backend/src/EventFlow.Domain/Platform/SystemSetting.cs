using EventFlow.Domain.Common;

namespace EventFlow.Domain.Platform;

/// <summary>Table <c>system_settings</c> (see docs/DATABASE_DESIGN.md).</summary>
public class SystemSetting : TimestampedEntity, IHasConcurrencyToken
{
    public required string Key { get; set; }
    public required string Value { get; set; }
    public Guid? UpdatedBy { get; set; }
    public uint RowVersion { get; set; }
}
