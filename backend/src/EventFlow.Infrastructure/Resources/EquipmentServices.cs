using System.Security.Cryptography;
using EventFlow.Application.Common;
using EventFlow.Domain.Inventory;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Resources;

/// <summary>Equipment categories: reference data; one in use by any item (deleted ones included) cannot be deleted.</summary>
public sealed class EquipmentCategoryService(EventFlowDbContext db)
{
    public async Task<IReadOnlyList<EquipmentCategoryResponse>> ListAsync(CancellationToken ct) =>
        await db.EquipmentCategories.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new EquipmentCategoryResponse(c.Id, c.Name, db.Equipment.Count(e => e.CategoryId == c.Id)))
            .ToListAsync(ct);

    public async Task<EquipmentCategoryResponse> CreateAsync(string name, CancellationToken ct)
    {
        var category = new EquipmentCategory { Name = name.Trim() };
        db.EquipmentCategories.Add(category);
        await SaveAsync(ct);
        return new EquipmentCategoryResponse(category.Id, category.Name, 0);
    }

    public async Task<EquipmentCategoryResponse> UpdateAsync(Guid id, string name, CancellationToken ct)
    {
        var category = await db.EquipmentCategories.FirstOrDefaultAsync(c => c.Id == id, ct)
                       ?? throw ProblemException.NotFound("The category does not exist.");
        category.Name = name.Trim();
        await SaveAsync(ct);
        return new EquipmentCategoryResponse(category.Id, category.Name, await db.Equipment.CountAsync(e => e.CategoryId == id, ct));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var category = await db.EquipmentCategories.FirstOrDefaultAsync(c => c.Id == id, ct)
                       ?? throw ProblemException.NotFound("The category does not exist.");
        var used = await db.Equipment.IgnoreQueryFilters().CountAsync(e => e.CategoryId == id, ct);
        if (used > 0)
        {
            throw ProblemException.Conflict(ProblemTypes.CategoryInUse, "Equipment items still use this category.",
                new Dictionary<string, object?> { ["equipmentCount"] = used });
        }

        db.EquipmentCategories.Remove(category);
        await db.SaveChangesAsync(ct);
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_equipment_categories_name"))
        {
            throw ProblemException.Conflict(ProblemTypes.DuplicateName, "Another category already uses this name.");
        }
    }
}

/// <summary>
/// Equipment items: list, read, create, edit (If-Match), soft delete, and stock adjustments for non-serialized items.
/// Anything that changes <c>total_quantity</c> runs under the equipment row lock (<see cref="LockOrder"/>).
/// </summary>
public sealed class EquipmentService(
    EventFlowDbContext db, EquipmentStock stock, PlatformSettings settings, AuditWriter audit, ICurrentUserAccessor currentUser,
    TimeProvider timeProvider)
{
    public static readonly string[] SortFields = ["name", "sku", "createdAt", "totalQuantity", "dailyRate"];

    private const int SkuAttempts = 10;

    public async Task<PagedResponse<EquipmentSummary>> ListAsync(EquipmentListQuery filter, PageRequest page, SortRequest sort, CancellationToken ct)
    {
        var query = db.Equipment.AsNoTracking();
        if (filter.CategoryId is { } categoryId)
        {
            query = query.Where(e => e.CategoryId == categoryId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + EventService.EscapeLike(filter.Search.Trim()) + "%";
            query = query.Where(e => EF.Functions.ILike(e.Name, pattern, "\\") || EF.Functions.ILike(e.Sku, pattern, "\\"));
        }

        if (filter.Active is { } active)
        {
            query = query.Where(e => e.IsActive == active);
        }

        if (filter.Serialized is { } serialized)
        {
            query = query.Where(e => e.IsSerialized == serialized);
        }

        query = (sort.Field.ToLowerInvariant(), sort.Descending) switch
        {
            ("sku", false) => query.OrderBy(e => e.Sku).ThenBy(e => e.Id),
            ("sku", true) => query.OrderByDescending(e => e.Sku).ThenBy(e => e.Id),
            ("createdat", false) => query.OrderBy(e => e.CreatedAt).ThenBy(e => e.Id),
            ("createdat", true) => query.OrderByDescending(e => e.CreatedAt).ThenBy(e => e.Id),
            ("totalquantity", false) => query.OrderBy(e => e.TotalQuantity).ThenBy(e => e.Id),
            ("totalquantity", true) => query.OrderByDescending(e => e.TotalQuantity).ThenBy(e => e.Id),
            ("dailyrate", false) => query.OrderBy(e => e.DailyRate).ThenBy(e => e.Id),
            ("dailyrate", true) => query.OrderByDescending(e => e.DailyRate).ThenBy(e => e.Id),
            (_, true) => query.OrderByDescending(e => e.Name).ThenBy(e => e.Id),
            _ => query.OrderBy(e => e.Name).ThenBy(e => e.Id),
        };

        var total = await query.CountAsync(ct);
        var rows = await (
                from e in query
                join c in db.EquipmentCategories on e.CategoryId equals c.Id
                select new { e, CategoryName = c.Name })
            .Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var capacity = await stock.ReadAsync(rows.Select(r => r.e.Id).ToList(), ct);
        var items = rows.Select(r => new EquipmentSummary(r.e.Id, r.e.CategoryId, r.CategoryName, r.e.Name, r.e.Sku, r.e.UnitOfMeasure,
            r.e.TotalQuantity, capacity.TryGetValue(r.e.Id, out var s) ? s.Capacity : r.e.TotalQuantity, Money.Format(r.e.DailyRate),
            r.e.Currency, r.e.IsSerialized, r.e.IsActive)).ToList();
        return PagedResponse<EquipmentSummary>.Create(items, page, total);
    }

    public async Task<EquipmentResponse> GetAsync(Guid id, CancellationToken ct) => await ToResponseAsync(await FindAsync(id, ct), ct);

    public async Task<EquipmentResponse> CreateAsync(EquipmentCommand command, CancellationToken ct)
    {
        await EnsureCategoryAsync(command.CategoryId, ct);
        var currency = await CurrencyAsync(command.Currency, ct);
        if (command.IsSerialized && command.InitialQuantity is > 0)
        {
            throw ProblemException.Validation("initialQuantity",
                "A serialized item starts with no stock: add its units with POST /equipment/{id}/units.");
        }

        var generated = string.IsNullOrWhiteSpace(command.Sku);
        for (var attempt = 0; ; attempt++)
        {
            var equipment = new Equipment
            {
                CategoryId = command.CategoryId, Name = command.Name.Trim(), Sku = generated ? SuggestSku(command.Name) : NormalizeSku(command.Sku!),
                Currency = currency, IsSerialized = command.IsSerialized, TotalQuantity = command.IsSerialized ? 0 : command.InitialQuantity ?? 0,
            };
            Apply(equipment, command);
            db.Equipment.Add(equipment);
            try
            {
                await db.SaveChangesAsync(ct);
                return await ToResponseAsync(equipment, ct);
            }
            catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_equipment_sku"))
            {
                db.ChangeTracker.Clear();
                if (!generated || attempt >= SkuAttempts)
                {
                    throw ProblemException.Conflict(ProblemTypes.DuplicateSku, "Another item already uses this SKU.");
                }
            }
        }
    }

    public async Task<EquipmentResponse> UpdateAsync(Guid id, EquipmentCommand command, uint version, CancellationToken ct)
    {
        var equipment = await FindAsync(id, ct, track: true);
        if (equipment.RowVersion != version)
        {
            throw EventService.PreconditionFailed();
        }

        if (command.IsSerialized != equipment.IsSerialized)
        {
            throw ProblemException.Unprocessable(equipment.IsSerialized ? ProblemTypes.EquipmentSerialized : ProblemTypes.EquipmentNotSerialized,
                "Whether an item is serialized cannot change after it is created.");
        }

        if (command.InitialQuantity is not null)
        {
            throw ProblemException.Validation("initialQuantity", "Change stock with POST /equipment/{id}/stock-adjustments.");
        }

        await EnsureCategoryAsync(command.CategoryId, ct);
        equipment.Currency = await CurrencyAsync(command.Currency, ct);
        equipment.CategoryId = command.CategoryId;
        equipment.Name = command.Name.Trim();
        if (!string.IsNullOrWhiteSpace(command.Sku))
        {
            equipment.Sku = NormalizeSku(command.Sku);
        }

        Apply(equipment, command);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw EventService.PreconditionFailed();
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_equipment_sku"))
        {
            throw ProblemException.Conflict(ProblemTypes.DuplicateSku, "Another item already uses this SKU.");
        }

        return await ToResponseAsync(equipment, ct);
    }

    /// <summary>Soft delete. 409 equipment-in-use while a Confirmed allocation or an unexpired hold ends in the future.</summary>
    public async Task DeleteAsync(Guid id, uint? version, CancellationToken ct)
    {
        await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEquipmentAsync(db, [id], c);
            var equipment = await FindAsync(id, c, track: true);
            if (version is { } v && equipment.RowVersion != v)
            {
                throw EventService.PreconditionFailed();
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var active = await RawSql.ScalarAsync<long>(db,
                """
                SELECT count(*) FROM resource_allocations
                 WHERE equipment_id = @p0 AND upper(during) > @p1
                   AND (status = 'Confirmed' OR (status = 'Held' AND hold_expires_at > @p1))
                """, [id, now], c);
            if (active > 0)
            {
                throw ProblemException.Conflict(ProblemTypes.EquipmentInUse,
                    "The item has allocations that end in the future. Release them first.",
                    new Dictionary<string, object?> { ["activeAllocations"] = active });
            }

            equipment.DeletedAt = now;
            audit.Add(ResourceAuditActions.EquipmentDeleted, ResourceAuditActions.EquipmentEntity, id.ToString(), currentUser.UserId);
            await db.SaveChangesAsync(c);
            return true;
        }, ct);
    }

    /// <summary>
    /// Adds <paramref name="delta"/> to a non-serialized item's stock under its row lock (never below 0). A reduction
    /// may leave existing allocations short: it is allowed, and the future shortage segments come back as warnings.
    /// </summary>
    public async Task<StockAdjustmentResponse> AdjustStockAsync(Guid id, int delta, string reason, CancellationToken ct)
    {
        var actorId = currentUser.UserId;
        return await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEquipmentAsync(db, [id], c);
            var equipment = await FindAsync(id, c, track: true);
            if (equipment.IsSerialized)
            {
                throw ProblemException.Unprocessable(ProblemTypes.EquipmentSerialized,
                    "A serialized item's stock is its units: add, retire or repair units instead.");
            }

            var previous = equipment.TotalQuantity;
            if (previous + delta < 0)
            {
                throw ProblemException.Conflict(ProblemTypes.StockBelowZero, "Stock cannot go below zero.",
                    new Dictionary<string, object?> { ["totalQuantity"] = previous, ["delta"] = delta });
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var shortBefore = await stock.FutureAsync(id, now, c);
            equipment.TotalQuantity = previous + delta;
            audit.Add(ResourceAuditActions.StockAdjusted, ResourceAuditActions.EquipmentEntity, id.ToString(), actorId,
                new { previous, delta, totalQuantity = equipment.TotalQuantity, reason = reason.Trim() });
            await db.SaveChangesAsync(c);
            await stock.NotifyIfWorseAsync(id, shortBefore, now, c);

            var warnings = await FutureShortagesAsync(id, c);
            return new StockAdjustmentResponse(await ToResponseAsync(equipment, c), delta, warnings);
        }, ct);
    }

    /// <summary>Shortage segments of one item from now until its last active allocation ends.</summary>
    internal async Task<IReadOnlyList<ShortageWarning>> FutureShortagesAsync(Guid id, CancellationToken ct) =>
        (await stock.FutureAsync(id, timeProvider.GetUtcNow().UtcDateTime, ct))
            .Select(s => new ShortageWarning(s.From, s.To, s.Capacity, s.Demand, s.Shortfall)).ToList();

    internal async Task<Equipment> FindAsync(Guid id, CancellationToken ct, bool track = false)
    {
        var query = track ? db.Equipment : db.Equipment.AsNoTracking();
        return await query.FirstOrDefaultAsync(e => e.Id == id, ct) ?? throw ProblemException.NotFound("The equipment item does not exist.");
    }

    internal async Task<EquipmentResponse> ToResponseAsync(Equipment e, CancellationToken ct)
    {
        var category = await db.EquipmentCategories.AsNoTracking().Where(c => c.Id == e.CategoryId).Select(c => c.Name).FirstAsync(ct);
        UnitCounts? units = null;
        var capacity = e.TotalQuantity;
        if (e.IsSerialized)
        {
            var counts = await db.EquipmentUnits.AsNoTracking().Where(u => u.EquipmentId == e.Id)
                .GroupBy(u => u.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
            units = new UnitCounts(counts.GetValueOrDefault(EquipmentUnitStatus.Available), counts.GetValueOrDefault(EquipmentUnitStatus.InUse),
                counts.GetValueOrDefault(EquipmentUnitStatus.Maintenance), counts.GetValueOrDefault(EquipmentUnitStatus.Retired));
            capacity = units.Available + units.InUse;
        }

        return new EquipmentResponse(e.Id, e.CategoryId, category, e.Name, e.Sku, e.Description, e.UnitOfMeasure, e.TotalQuantity, capacity,
            Money.Format(e.DailyRate), e.Currency, e.IsSerialized, e.IsActive, units, e.CreatedAt, e.UpdatedAt,
            e.RowVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>A SKU suggestion: up to 6 letters or digits of the name and 6 random hex digits, e.g. <c>PROJEC-3F9A1C</c>.</summary>
    public static string SuggestSku(string name)
    {
        var prefix = new string(name.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).Take(6).ToArray());
        return $"{(prefix.Length == 0 ? "EQ" : prefix)}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(3))}";
    }

    public static string NormalizeSku(string sku) => sku.Trim().ToUpperInvariant();

    private static void Apply(Equipment e, EquipmentCommand command)
    {
        e.Description = VenueService.Normalize(command.Description);
        e.UnitOfMeasure = VenueService.Normalize(command.UnitOfMeasure) ?? "unit";
        e.DailyRate = command.DailyRate;
        e.IsActive = command.IsActive;
    }

    private async Task EnsureCategoryAsync(Guid categoryId, CancellationToken ct)
    {
        if (!await db.EquipmentCategories.AnyAsync(c => c.Id == categoryId, ct))
        {
            throw ProblemException.Validation("categoryId", "The category does not exist.");
        }
    }

    private async Task<string> CurrencyAsync(string? requested, CancellationToken ct)
    {
        var platform = await settings.DefaultCurrencyAsync(ct);
        if (!string.IsNullOrWhiteSpace(requested) && !string.Equals(requested.Trim(), platform, StringComparison.OrdinalIgnoreCase))
        {
            throw ProblemException.Unprocessable(ProblemTypes.CurrencyNotAllowed, $"Equipment rates must be in {platform}.");
        }

        return platform;
    }
}

/// <summary>
/// Units of serialized items (serial numbers unique per item, decision Q6). Adding a unit or changing its status runs
/// under the item's row lock and recomputes <c>total_quantity</c> (the units that are not Retired) in the same
/// transaction. InUse is set and cleared only by movements.
/// </summary>
public sealed class EquipmentUnitService(
    EventFlowDbContext db, EquipmentService equipment, EquipmentStock stock, AuditWriter audit, ICurrentUserAccessor currentUser,
    TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<EquipmentUnitResponse>> ListAsync(Guid equipmentId, CancellationToken ct)
    {
        await equipment.FindAsync(equipmentId, ct);
        var units = await db.EquipmentUnits.AsNoTracking().Where(u => u.EquipmentId == equipmentId)
            .OrderBy(u => u.SerialNumber).ThenBy(u => u.Id).ToListAsync(ct);
        return units.Select(ToResponse).ToList();
    }

    public async Task<EquipmentUnitResponse> AddAsync(Guid equipmentId, string serialNumber, EquipmentUnitStatus? status, CancellationToken ct)
    {
        var initial = status ?? EquipmentUnitStatus.Available;
        if (initial is EquipmentUnitStatus.InUse or EquipmentUnitStatus.Retired)
        {
            throw ProblemException.Validation("status", "A new unit is Available or Maintenance.");
        }

        var actorId = currentUser.UserId;
        return await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEquipmentAsync(db, [equipmentId], c);
            var item = await equipment.FindAsync(equipmentId, c);
            if (!item.IsSerialized)
            {
                throw ProblemException.Unprocessable(ProblemTypes.EquipmentNotSerialized,
                    "This item is not serialized: change its stock with POST /equipment/{id}/stock-adjustments.");
            }

            var unit = new EquipmentUnit { EquipmentId = equipmentId, SerialNumber = serialNumber.Trim(), Status = initial };
            db.EquipmentUnits.Add(unit);
            audit.Add(ResourceAuditActions.UnitAdded, ResourceAuditActions.UnitEntity, unit.Id.ToString(), actorId,
                new { equipmentId, unit.SerialNumber, status = initial.ToString() });
            await SaveAsync(c);
            await stock.RecomputeSerializedTotalAsync(equipmentId, timeProvider.GetUtcNow().UtcDateTime, actorId, c);
            return ToResponse(unit);
        }, ct);
    }

    /// <summary>Renames a unit or changes its status by hand (Available ↔ Maintenance, → Retired). Optional If-Match.</summary>
    public async Task<EquipmentUnitResponse> UpdateAsync(Guid id, string serialNumber, EquipmentUnitStatus status, uint? version, CancellationToken ct)
    {
        var found = await db.EquipmentUnits.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct)
                    ?? throw ProblemException.NotFound("The unit does not exist.");
        var actorId = currentUser.UserId;
        return await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEquipmentAsync(db, [found.EquipmentId], c);
            await equipment.FindAsync(found.EquipmentId, c); // 404 once the item is deleted
            var unit = await db.EquipmentUnits.FirstAsync(u => u.Id == id, c);
            if (version is { } v && unit.RowVersion != v)
            {
                throw EventService.PreconditionFailed();
            }

            if (!MovementRules.CanChangeByHand(unit.Status, status))
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidUnitStatus,
                    unit.Status == EquipmentUnitStatus.InUse
                        ? "The unit is checked out; record its return, damage or loss on the allocation."
                        : $"A unit cannot go from {unit.Status} to {status} by hand.",
                    new Dictionary<string, object?> { ["unitStatus"] = unit.Status.ToString(), ["requestedStatus"] = status.ToString() });
            }

            var previous = new { unit.SerialNumber, Status = unit.Status.ToString() };
            // Moving a usable unit to Maintenance or Retired lowers the item's capacity.
            var leaving = unit.Status is EquipmentUnitStatus.Available or EquipmentUnitStatus.InUse
                          && status is EquipmentUnitStatus.Maintenance or EquipmentUnitStatus.Retired;
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var shortBefore = leaving ? await stock.FutureAsync(unit.EquipmentId, now, c) : [];
            unit.SerialNumber = serialNumber.Trim();
            unit.Status = status;
            audit.Add(ResourceAuditActions.UnitChanged, ResourceAuditActions.UnitEntity, id.ToString(), actorId,
                new { unit.EquipmentId, previous, serialNumber = unit.SerialNumber, status = status.ToString() });
            await SaveAsync(c);
            await stock.RecomputeSerializedTotalAsync(unit.EquipmentId, now, actorId, c);
            if (leaving)
            {
                await stock.NotifyIfWorseAsync(unit.EquipmentId, shortBefore, now, c);
            }

            return ToResponse(unit);
        }, ct);
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw EventService.PreconditionFailed();
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_equipment_units_equipment_id_serial_number"))
        {
            throw ProblemException.Conflict(ProblemTypes.DuplicateSerialNumber, "This item already has a unit with this serial number.");
        }
    }

    internal static EquipmentUnitResponse ToResponse(EquipmentUnit u) =>
        new(u.Id, u.EquipmentId, u.SerialNumber, u.Status, u.CreatedAt, u.UpdatedAt,
            u.RowVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
