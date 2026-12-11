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

namespace EventFlow.Infrastructure.Persistence.Configurations.Access;

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.ToTable("refresh_tokens", t =>
        {
            t.HasCheckConstraint("ck_refresh_tokens_token_hash_length", "octet_length(token_hash) = 32");
            t.HasCheckConstraint("ck_refresh_tokens_expiry", "expires_at > created_at");
            t.HasCheckConstraint("ck_refresh_tokens_revocation", "(revoked_at IS NULL) = (revoke_reason IS NULL)");
        });
        b.Property(x => x.TokenHash).HasColumnType("bytea");
        b.Property(x => x.RevokeReason).HasMaxLength(100);
        b.RefersToUser(x => x.UserId);
        b.RefersTo<RefreshToken, RefreshToken>(x => x.ReplacedByTokenId);
        b.HasIndex(x => x.TokenHash).IsUnique().HasDatabaseName("ux_refresh_tokens_token_hash");
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.FamilyId);
        b.HasIndex(x => x.ReplacedByTokenId);
        b.HasIndex(x => x.ExpiresAt);
    }
}
