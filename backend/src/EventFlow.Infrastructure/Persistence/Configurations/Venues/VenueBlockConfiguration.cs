using EventFlow.Domain.Access;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Attendance;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Domain.Inventory;
using EventFlow.Domain.Platform;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Identity;
using EventFlow.Infrastructure.Persistence.ModelBuilding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EventFlow.Infrastructure.Persistence.Configurations.Venues;

internal sealed class VenueBlockConfiguration : IEntityTypeConfiguration<VenueBlock>
{
    public void Configure(EntityTypeBuilder<VenueBlock> b)
    {
        // venue_id is indexed by the GiST exclusion constraint ex_venue_blocks_no_overlap (raw-SQL migration).
        b.ToTable("venue_blocks");
        b.Property(x => x.Reason).HasMaxLength(500);
        b.RefersTo<VenueBlock, Venue>(x => x.VenueId);
    }
}
