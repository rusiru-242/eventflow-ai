using EventFlow.Domain.Access;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Events;
using EventFlow.Domain.Inventory;
using EventFlow.Domain.Platform;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Persistence.Seeding;

/// <summary>
/// Inserts missing reference rows by natural key (role name, permission code, slug, code, name, key).
/// Existing rows are never changed or removed, so admin edits survive re-runs.
/// </summary>
internal sealed class ReferenceDataSeeder(EventFlowDbContext db)
{
    public async Task<int> SeedAsync(CancellationToken cancellationToken)
    {
        var roles = await db.Roles.ToDictionaryAsync(r => r.NormalizedName!, cancellationToken);
        foreach (var definition in ReferenceData.SystemRoles)
        {
            var normalized = Normalize(definition.Name);
            if (roles.ContainsKey(normalized))
            {
                continue;
            }

            var role = new ApplicationRole
            {
                Name = definition.Name,
                NormalizedName = normalized,
                Description = definition.Description,
                IsSystem = true,
                ConcurrencyStamp = Guid.NewGuid().ToString(),
            };
            db.Roles.Add(role);
            roles[normalized] = role;
        }

        var permissions = await db.Permissions.ToDictionaryAsync(p => p.Code, StringComparer.Ordinal, cancellationToken);
        foreach (var definition in ReferenceData.Permissions.Where(d => !permissions.ContainsKey(d.Code)))
        {
            var permission = new Permission { Code = definition.Code, Module = definition.Module, Description = definition.Description };
            db.Permissions.Add(permission);
            permissions[definition.Code] = permission;
        }

        var existingLinks = (await db.RolePermissions.Select(rp => new { rp.RoleId, rp.PermissionId }).ToListAsync(cancellationToken))
            .Select(x => (x.RoleId, x.PermissionId))
            .ToHashSet();
        foreach (var (roleName, codes) in ReferenceData.RolePermissions)
        {
            var roleId = roles[Normalize(roleName)].Id;
            foreach (var code in codes)
            {
                var permissionId = permissions[code].Id;
                if (existingLinks.Add((roleId, permissionId)))
                {
                    db.RolePermissions.Add(new RolePermission { RoleId = roleId, PermissionId = permissionId });
                }
            }
        }

        var categorySlugs = await db.EventCategories.Select(c => c.Slug).ToListAsync(cancellationToken);
        foreach (var category in ReferenceData.EventCategories.Where(c => !categorySlugs.Contains(c.Slug)))
        {
            db.EventCategories.Add(new EventCategory { Name = category.Name, Slug = category.Slug });
        }

        var featureCodes = await db.VenueFeatures.Select(f => f.Code).ToListAsync(cancellationToken);
        foreach (var feature in ReferenceData.VenueFeatures.Where(f => !featureCodes.Contains(f.Code)))
        {
            db.VenueFeatures.Add(new VenueFeature { Code = feature.Code, Name = feature.Name });
        }

        var equipmentCategoryNames = await db.EquipmentCategories.Select(c => c.Name).ToListAsync(cancellationToken);
        foreach (var name in ReferenceData.EquipmentCategories.Where(n => !equipmentCategoryNames.Contains(n)))
        {
            db.EquipmentCategories.Add(new EquipmentCategory { Name = name });
        }

        var ruleCodes = await db.BudgetRules.Select(r => r.Code).ToListAsync(cancellationToken);
        foreach (var rule in ReferenceData.BudgetRules.Where(r => !ruleCodes.Contains(r.Code)))
        {
            db.BudgetRules.Add(new BudgetRule
            {
                Code = rule.Code,
                Name = rule.Name,
                RuleType = rule.RuleType,
                Severity = rule.Severity,
                Parameters = rule.Parameters,
            });
        }

        var policyNames = await db.ApprovalPolicies.Select(p => p.Name).ToListAsync(cancellationToken);
        foreach (var policy in ReferenceData.ApprovalPolicies.Where(p => !policyNames.Contains(p.Name)))
        {
            db.ApprovalPolicies.Add(new ApprovalPolicy
            {
                Name = policy.Name,
                AppliesTo = policy.AppliesTo,
                Condition = policy.Condition,
                RequiredRoleId = roles[Normalize(policy.RequiredRole)].Id,
                MinApprovals = policy.MinApprovals,
                SortOrder = policy.SortOrder,
            });
        }

        var settingKeys = await db.SystemSettings.Select(s => s.Key).ToListAsync(cancellationToken);
        foreach (var (key, value) in ReferenceData.SystemSettings.Where(s => !settingKeys.Contains(s.Key)))
        {
            db.SystemSettings.Add(new SystemSetting { Key = key, Value = value });
        }

        var added = db.ChangeTracker.Entries().Count(e => e.State == EntityState.Added);
        await db.SaveChangesAsync(cancellationToken);
        return added;
    }

    /// <summary>Same normalisation as ASP.NET Core Identity's default <c>UpperInvariantLookupNormalizer</c>.</summary>
    internal static string Normalize(string value) => value.ToUpperInvariant();
}
