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

internal sealed class AiValidationResultConfiguration : IEntityTypeConfiguration<AiValidationResult>
{
    public void Configure(EntityTypeBuilder<AiValidationResult> b)
    {
        b.ToTable("ai_validation_results");
        b.Property(x => x.RuleCode).HasMaxLength(100);
        b.Property(x => x.Message).HasMaxLength(1000);
        b.Property(x => x.Details).IsJsonObject();
        b.RefersTo<AiValidationResult, AiProposal>(x => x.ProposalId);
        b.HasIndex(x => x.ProposalId);
    }
}
