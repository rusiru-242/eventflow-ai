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

namespace EventFlow.Infrastructure.Persistence.Configurations.Ai;

internal sealed class AiProposalItemConfiguration : IEntityTypeConfiguration<AiProposalItem>
{
    public void Configure(EntityTypeBuilder<AiProposalItem> b)
    {
        b.ToTable("ai_proposal_items", t =>
        {
            t.HasCheckConstraint("ck_ai_proposal_items_quantity", "quantity IS NULL OR quantity > 0");
            t.HasCheckConstraint("ck_ai_proposal_items_window", "ends_at IS NULL OR starts_at IS NULL OR ends_at > starts_at");
            t.HasCheckConstraint("ck_ai_proposal_items_amount", "amount IS NULL OR amount >= 0");
            t.HasCheckConstraint("ck_ai_proposal_items_rank", "rank > 0");
            t.HasCheckConstraint("ck_ai_proposal_items_type_shape",
                "(item_type = 'Venue' AND venue_id IS NOT NULL AND equipment_id IS NULL AND starts_at IS NOT NULL AND ends_at IS NOT NULL AND cost_category IS NULL) " +
                "OR (item_type = 'Equipment' AND equipment_id IS NOT NULL AND venue_id IS NULL AND quantity IS NOT NULL AND starts_at IS NOT NULL AND ends_at IS NOT NULL AND cost_category IS NULL) " +
                "OR (item_type = 'Cost' AND venue_id IS NULL AND equipment_id IS NULL AND amount IS NOT NULL AND cost_category IS NOT NULL)");
        });
        b.Property(x => x.Rank).HasDbDefault(1);
        b.RefersTo<AiProposalItem, AiProposal>(x => x.ProposalId);
        b.RefersTo<AiProposalItem, Venue>(x => x.VenueId);
        b.RefersTo<AiProposalItem, Equipment>(x => x.EquipmentId);
        b.HasIndex(x => new { x.ProposalId, x.ItemType, x.Rank });
        b.HasIndex(x => x.VenueId);
        b.HasIndex(x => x.EquipmentId);
    }
}
