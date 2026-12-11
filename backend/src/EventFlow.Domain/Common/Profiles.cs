namespace EventFlow.Domain.Common;

/// <summary>Every table has <c>created_at</c> and <c>updated_at</c> (UTC), set by a SaveChanges interceptor.</summary>
public interface IHasTimestamps
{
    DateTime CreatedAt { get; set; }

    DateTime UpdatedAt { get; set; }
}

/// <summary>Mutable aggregates record who created and last changed them (NULL = system or AI actor).</summary>
public interface IHasAuthors
{
    Guid? CreatedBy { get; set; }

    Guid? UpdatedBy { get; set; }
}

/// <summary>Optimistic concurrency token, mapped to the PostgreSQL <c>xmin</c> system column.</summary>
public interface IHasConcurrencyToken
{
    uint RowVersion { get; set; }
}

/// <summary>Soft delete. Allowed ONLY on events, venues and equipment.</summary>
public interface ISoftDeletable
{
    DateTime? DeletedAt { get; set; }
}

/// <summary>
/// Marker for append-only tables. A database trigger rejects UPDATE, DELETE and TRUNCATE (SQLSTATE EF003).
/// </summary>
public interface IAppendOnly;

/// <summary>Profile S: UUIDv7 primary key plus timestamps.</summary>
public abstract class Entity : IHasTimestamps
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>Profile M: <see cref="Entity"/> plus authorship and an <c>xmin</c> concurrency token.</summary>
public abstract class AggregateEntity : Entity, IHasAuthors, IHasConcurrencyToken
{
    public Guid? CreatedBy { get; set; }

    public Guid? UpdatedBy { get; set; }

    public uint RowVersion { get; set; }
}

/// <summary>Profile T: timestamps only; the table has a composite or natural key.</summary>
public abstract class TimestampedEntity : IHasTimestamps
{
    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
