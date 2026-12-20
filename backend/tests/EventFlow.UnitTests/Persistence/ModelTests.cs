using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.ModelBuilding;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EventFlow.UnitTests.Persistence;

/// <summary>Checks on the EF model itself (no database: the design-time factory's offline mode).</summary>
public sealed class ModelTests : IDisposable
{
    private readonly EventFlowDbContext _db = new DesignTimeDbContextFactory().CreateDbContext([DesignTimeDbContextFactory.OfflineArgument]);

    /// <summary>FKs whose only index is a GiST exclusion constraint/index created by raw SQL (migration 2).</summary>
    private static readonly HashSet<string> CoveredByRawSqlGist = new(StringComparer.Ordinal)
    {
        "venue_blocks.venue_id", "venue_reservations.venue_id", "resource_allocations.equipment_id",
    };

    private static readonly HashSet<string> AuthorColumns = new(StringComparer.Ordinal) { "created_by", "updated_by" };

    /// <summary>The design-time model keeps CHECK constraints and defaults (the runtime model drops them).</summary>
    private IEnumerable<IEntityType> EntityTypes =>
        _db.GetService<IDesignTimeModel>().Model.GetEntityTypes()
            .Where(t => !t.IsOwned() && t.ClrType != typeof(Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey)); // framework table (migration 10), not part of the designed 52

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Model_has_the_52_designed_tables()
    {
        EntityTypes.Select(t => t.GetTableName()).Distinct().Should().HaveCount(52);
    }

    [Fact]
    public void Every_enum_column_has_a_check_listing_exactly_its_values()
    {
        var enumColumns = 0;
        foreach (var entityType in EntityTypes)
        {
            var table = entityType.GetTableName()!;
            var checks = entityType.GetCheckConstraints().ToDictionary(c => c.Name!, c => c.Sql, StringComparer.Ordinal);

            foreach (var property in entityType.GetProperties())
            {
                var enumType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (!enumType.IsEnum)
                {
                    continue;
                }

                enumColumns++;
                var column = property.GetColumnName();
                var name = ModelConventions.EnumCheckName(table, column);
                checks.Should().ContainKey(name, $"{table}.{column} stores {enumType.Name}");
                checks[name].Should().Be(ModelConventions.EnumCheckSql(column, enumType));
                foreach (var value in Enum.GetNames(enumType))
                {
                    checks[name].Should().Contain($"'{value}'");
                }

                property.GetMaxLength().Should().Be(32);
            }
        }

        enumColumns.Should().BeGreaterThan(20);
    }

    [Fact]
    public void Every_entity_type_has_its_own_configuration_class()
    {
        var configured = typeof(EventFlowDbContext).Assembly.GetTypes()
            .SelectMany(t => t.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>))
            .Select(i => i.GetGenericArguments()[0])
            .ToHashSet();

        EntityTypes.Select(t => t.ClrType).Should().OnlyContain(t => configured.Contains(t));
    }

    [Fact]
    public void Every_foreign_key_is_covered_by_a_leading_unfiltered_index()
    {
        var uncovered = new List<string>();
        foreach (var entityType in EntityTypes)
        {
            var table = entityType.GetTableName()!;
            foreach (var foreignKey in entityType.GetForeignKeys())
            {
                var columns = foreignKey.Properties.Select(p => p.GetColumnName()).ToList();
                var key = $"{table}.{string.Join(",", columns)}";
                if (columns.All(AuthorColumns.Contains) || CoveredByRawSqlGist.Contains(key))
                {
                    continue;
                }

                var candidates = entityType.GetIndexes()
                    .Where(i => i.GetFilter() is null)
                    .Select(i => i.Properties)
                    .Append(entityType.FindPrimaryKey()!.Properties);
                if (!candidates.Any(props => props.Take(foreignKey.Properties.Count).SequenceEqual(foreignKey.Properties)))
                {
                    uncovered.Add(key);
                }
            }
        }

        uncovered.Should().BeEmpty("every FK needs an index (decision Q5 exempts only created_by/updated_by)");
    }

    [Fact]
    public void Every_table_has_timezone_aware_created_at_and_updated_at_with_defaults()
    {
        foreach (var entityType in EntityTypes)
        {
            foreach (var name in new[] { "created_at", "updated_at" })
            {
                var property = entityType.GetProperties().SingleOrDefault(p => p.GetColumnName() == name);
                property.Should().NotBeNull($"{entityType.GetTableName()} needs {name}");
                property!.GetColumnType().Should().Be("timestamp with time zone");
                property.GetDefaultValueSql().Should().Be("now()");
            }
        }
    }

    [Fact]
    public void Range_columns_have_a_bounded_half_open_check()
    {
        var ranges = 0;
        foreach (var entityType in EntityTypes)
        {
            foreach (var property in entityType.GetProperties().Where(p => p.GetColumnType() == "tstzrange"))
            {
                ranges++;
                var column = property.GetColumnName();
                var bounded = ModelConventions.HalfOpenRangeCheckSql(column);
                var expected = property.IsNullable ? $"{column} IS NULL OR ({bounded})" : bounded;
                entityType.GetCheckConstraints().Should().Contain(c =>
                    c.Name == $"ck_{entityType.GetTableName()}_{column}_bounded" && c.Sql == expected);
            }
        }

        ranges.Should().Be(4);
    }
}
