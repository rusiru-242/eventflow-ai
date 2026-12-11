using System.Linq.Expressions;
using System.Reflection;
using EventFlow.Domain.Common;
using EventFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace EventFlow.Infrastructure.Persistence.ModelBuilding;

/// <summary>
/// Model-wide rules applied after all entity configurations, so each rule has one source of truth:
/// profile columns, xmin tokens, soft-delete filters, enum CHECKs, tstzrange columns and currency checks.
/// </summary>
public static class ModelConventions
{
    public const int EnumMaxLength = 32;

    public static void Apply(ModelBuilder builder)
    {
        foreach (var entityType in builder.Model.GetEntityTypes().ToList())
        {
            var clr = entityType.ClrType;
            var entity = builder.Entity(clr);
            var table = entityType.GetTableName()
                ?? throw new InvalidOperationException($"Entity {clr.Name} must be mapped to a table.");

            if (typeof(IHasTimestamps).IsAssignableFrom(clr))
            {
                ConfigureTimestamp(entity.Property(nameof(IHasTimestamps.CreatedAt)));
                ConfigureTimestamp(entity.Property(nameof(IHasTimestamps.UpdatedAt)));
            }

            if (typeof(IHasAuthors).IsAssignableFrom(clr))
            {
                // FKs kept, deliberately NOT indexed (decision Q5).
                entity.HasOne(typeof(ApplicationUser)).WithMany()
                    .HasForeignKey(nameof(IHasAuthors.CreatedBy)).OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName($"fk_{table}_users_created_by");
                entity.HasOne(typeof(ApplicationUser)).WithMany()
                    .HasForeignKey(nameof(IHasAuthors.UpdatedBy)).OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName($"fk_{table}_users_updated_by");
            }

            if (typeof(IHasConcurrencyToken).IsAssignableFrom(clr))
            {
                // Npgsql maps a uint row version to the PostgreSQL xmin system column (no DDL).
                entity.Property(nameof(IHasConcurrencyToken.RowVersion)).IsRowVersion();
            }

            if (typeof(ISoftDeletable).IsAssignableFrom(clr))
            {
                entity.HasQueryFilter(BuildNotDeletedFilter(clr));
            }

            foreach (var property in entityType.GetDeclaredProperties().ToList())
            {
                ConfigureProperty(entityType, property, table);
            }
        }
    }

    /// <summary>All enum values as the SQL list used in CHECK constraints.</summary>
    public static string EnumCheckSql(string column, Type enumType) =>
        $"{column} IN ({string.Join(", ", Enum.GetNames(enumType).Select(n => $"'{n}'"))})";

    /// <summary>Bounded half-open range check ("HOR" in the design).</summary>
    public static string HalfOpenRangeCheckSql(string column) =>
        $"NOT isempty({column}) AND NOT lower_inf({column}) AND NOT upper_inf({column}) " +
        $"AND lower_inc({column}) AND NOT upper_inc({column})";

    public static string EnumCheckName(string table, string column) => $"ck_{table}_{column}_enum";

    private static void ConfigureProperty(IMutableEntityType entityType, IMutableProperty property, string table)
    {
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        var column = property.GetColumnName();

        if (type.IsEnum)
        {
            property.SetValueConverter((ValueConverter)Activator.CreateInstance(
                typeof(EnumToStringConverter<>).MakeGenericType(type), [null])!);
            property.SetMaxLength(EnumMaxLength);
            entityType.AddCheckConstraint(EnumCheckName(table, column), EnumCheckSql(column, type));
        }
        else if (type == typeof(TimeWindow))
        {
            var sql = HalfOpenRangeCheckSql(column);
            entityType.AddCheckConstraint($"ck_{table}_{column}_bounded",
                property.IsNullable ? $"{column} IS NULL OR ({sql})" : sql);
        }
        else if (property.Name == "Currency" && type == typeof(string))
        {
            property.SetColumnType("char(3)");
            entityType.AddCheckConstraint($"ck_{table}_currency_format",
                property.IsNullable ? "currency IS NULL OR currency ~ '^[A-Z]{3}$'" : "currency ~ '^[A-Z]{3}$'");
        }
    }

    private static void ConfigureTimestamp(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder property) =>
        property.HasColumnType("timestamp with time zone").HasDefaultValueSql("now()").ValueGeneratedNever();

    private static LambdaExpression BuildNotDeletedFilter(Type clr)
    {
        var parameter = Expression.Parameter(clr, "e");
        var deletedAt = Expression.Property(parameter, clr.GetProperty(nameof(ISoftDeletable.DeletedAt), BindingFlags.Public | BindingFlags.Instance)!);
        return Expression.Lambda(Expression.Equal(deletedAt, Expression.Constant(null, typeof(DateTime?))), parameter);
    }
}
