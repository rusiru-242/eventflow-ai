using EventFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EventFlow.Infrastructure.Persistence.ModelBuilding;

/// <summary>Small helpers that keep the entity configurations close to the design document.</summary>
internal static class BuilderExtensions
{
    /// <summary>A database DEFAULT that is also always sent by EF (avoids EF's CLR-sentinel pitfall for bool/int defaults).</summary>
    public static PropertyBuilder<T> HasDbDefault<T>(this PropertyBuilder<T> property, T value) =>
        property.HasDefaultValue(value).ValueGeneratedNever();

    public static PropertyBuilder<T> HasDbDefaultSql<T>(this PropertyBuilder<T> property, string sql) =>
        property.HasDefaultValueSql(sql).ValueGeneratedNever();

    /// <summary><c>jsonb NOT NULL DEFAULT '{}'</c>.</summary>
    public static PropertyBuilder<string> IsJsonObject(this PropertyBuilder<string> property) =>
        property.HasColumnType("jsonb").HasDbDefaultSql("'{}'::jsonb");

    /// <summary><c>jsonb</c> without a default (nullability follows the property).</summary>
    public static PropertyBuilder<T> IsJson<T>(this PropertyBuilder<T> property) =>
        property.HasColumnType("jsonb");

    /// <summary>Required FK to <c>users</c>, ON DELETE RESTRICT.</summary>
    public static ReferenceCollectionBuilder<ApplicationUser, T> RefersToUser<T>(
        this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> foreignKey)
        where T : class =>
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(foreignKey).OnDelete(DeleteBehavior.Restrict);

    /// <summary>FK to another entity, ON DELETE RESTRICT unless specified.</summary>
    public static ReferenceCollectionBuilder<TPrincipal, T> RefersTo<T, TPrincipal>(
        this EntityTypeBuilder<T> builder,
        System.Linq.Expressions.Expression<Func<T, object?>> foreignKey,
        DeleteBehavior onDelete = DeleteBehavior.Restrict)
        where T : class
        where TPrincipal : class =>
        builder.HasOne<TPrincipal>().WithMany().HasForeignKey(foreignKey).OnDelete(onDelete);
}
