using EventFlow.Domain.Common;

namespace EventFlow.Domain.Attendance;

/// <summary>Table <c>check_ins</c> (see docs/DATABASE_DESIGN.md).</summary>
public class CheckIn : Entity, IAppendOnly
{
    public Guid TicketId { get; set; }
    public DateTime CheckedInAt { get; set; }
    public Guid CheckedInBy { get; set; }
    public string? DeviceInfo { get; set; }
}
