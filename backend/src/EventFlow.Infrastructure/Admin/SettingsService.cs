using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using EventFlow.Application.Common;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Approvals;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Admin;

/// <summary>
/// GET/PUT /settings: a typed allow-list of <c>system_settings</c> keys. A key without a row has its default. Every
/// change is audited with the value before and after. <c>currency.default</c> is shown but cannot be changed (amounts
/// are stored in it). Each editable setting changes behaviour: see its description.
/// </summary>
public sealed class SettingsService(
    EventFlowDbContext db, ICurrentUserAccessor currentUser, AuditWriter audit, IOptions<ApprovalOptions> approvals)
{
    public const string UpdatedAction = "settings.updated";

    public async Task<IReadOnlyList<SettingResponse>> ListAsync(CancellationToken ct)
    {
        var rows = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, ct);
        return [.. Definitions().Select(d =>
        {
            var row = rows.GetValueOrDefault(d.Key);
            return new SettingResponse(d.Key, d.Type, Element(row?.Value ?? d.Default), d.Label, d.Description, d.ReadOnly, d.Min,
                d.Max, row?.UpdatedAt);
        })];
    }

    /// <summary>
    /// One version for the whole settings page: it changes whenever any stored setting is created or changed (a hash of every
    /// row's key and <c>xmin</c>), so a save made from a stale page is a 412 instead of silently overwriting a colleague's edit.
    /// </summary>
    public async Task<uint> VersionAsync(CancellationToken ct)
    {
        var rows = await db.SystemSettings.AsNoTracking().Select(s => new { s.Key, s.RowVersion }).ToListAsync(ct);
        return Version(rows.Select(r => (r.Key, r.RowVersion)));
    }

    private static uint Version(IEnumerable<(string Key, uint RowVersion)> rows)
    {
        var hash = 2166136261u;
        foreach (var (key, version) in rows.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            foreach (var ch in key)
            {
                hash = unchecked((hash ^ ch) * 16777619u);
            }

            hash = unchecked((hash ^ version) * 16777619u);
        }

        return hash;
    }

    public async Task<IReadOnlyList<SettingResponse>> UpdateAsync(IReadOnlyList<SettingChange> changes, uint expectedVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var definitions = Definitions().ToDictionary(d => d.Key, StringComparer.Ordinal);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var change in changes)
        {
            if (!definitions.TryGetValue(change.Key, out var definition))
            {
                errors[change.Key] = ["Unknown setting."];
            }
            else if (definition.ReadOnly)
            {
                errors[change.Key] = ["This setting is read-only."];
            }
            else if (Normalize(definition, change.Value) is not { } json)
            {
                errors[change.Key] = [definition.Rule];
            }
            else if (!values.TryAdd(change.Key, json))
            {
                errors[change.Key] = ["Give each setting once."];
            }
        }

        if (errors.Count > 0)
        {
            throw ProblemException.Validation(errors);
        }

        await db.InTransactionAsync(async c =>
        {
            // One writer at a time, then compare the page's version with the stored one (the check and the write are atomic).
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7710018)", c);
            var all = await db.SystemSettings.ToListAsync(c);
            if (Version(all.Select(r => (r.Key, r.RowVersion))) != expectedVersion)
            {
                throw new ProblemException(StatusCodes.Status412PreconditionFailed, ProblemTypes.PreconditionFailed,
                    "The settings were changed by someone else since you loaded them. Reload and apply your change again.");
            }

            var rows = all.Where(s => values.ContainsKey(s.Key)).ToDictionary(s => s.Key);
            var changed = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (key, json) in values)
            {
                var row = rows.GetValueOrDefault(key);
                var before = row?.Value ?? definitions[key].Default;
                if (JsonElement.DeepEquals(Element(before), Element(json)))
                {
                    continue;
                }

                if (row is null)
                {
                    db.SystemSettings.Add(new SystemSetting { Key = key, Value = json, UpdatedBy = currentUser.UserId });
                }
                else
                {
                    row.Value = json;
                    row.UpdatedBy = currentUser.UserId;
                }

                changed[key] = new { before = Element(before), after = Element(json) };
            }

            if (changed.Count > 0)
            {
                audit.Add(UpdatedAction, "SystemSetting", "settings", currentUser.UserId, changed);
                await db.SaveChangesAsync(c);
            }

            return true;
        }, ct);
        return await ListAsync(ct);
    }

    private Definition[] Definitions() =>
    [
        new(PlatformSettings.PlatformNameKey, "string", JsonSerializer.Serialize(PlatformSettings.DefaultPlatformName),
            "Platform name", "Named in the footer of notification e-mails.", "Use 2 to 60 characters.", Min: 2, Max: 60),
        new(PlatformSettings.ContactEmailKey, "email", "\"\"", "Contact e-mail",
            "Added to notification e-mails as the address for questions. Empty: no address.",
            "Enter an e-mail address, or leave it empty.", Max: 254),
        new(PlatformSettings.ReminderHoursKey, "integer",
            ((int)Math.Clamp(approvals.Value.ReminderAfter.TotalHours, 1, 168)).ToString(CultureInfo.InvariantCulture),
            "Approval reminder (hours)", "A request waiting this long reminds its approvers, and again after each further period.",
            "Use a whole number of hours from 1 to 168.", Min: 1, Max: 168),
        new(PlatformSettings.EmailEnabledKey, "boolean", "true", "Notification e-mails",
            "Turns every notification e-mail on or off platform-wide (account e-mails are always sent).", "Use true or false."),
        new(ReferenceData.DefaultCurrencyKey, "string", "\"LKR\"", "Currency", "All prices and budgets use it.", "Read-only.",
            ReadOnly: true),
    ];

    private static string? Normalize(Definition d, JsonElement value)
    {
        switch (d.Type)
        {
            case "boolean":
                return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetRawText() : null;
            case "integer":
                return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= d.Min && number <= d.Max
                    ? number.ToString(CultureInfo.InvariantCulture)
                    : null;
            default:
                if (value.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                var text = value.GetString()!.Trim();
                var ok = text.Length >= (d.Min ?? 0) && text.Length <= (d.Max ?? 200) && !text.Any(char.IsControl) &&
                         (d.Type != "email" || text.Length == 0 || (MailAddress.TryCreate(text, out var mail) && mail.Address == text));
                return ok ? JsonSerializer.Serialize(text) : null;
        }
    }

    private static JsonElement Element(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private sealed record Definition(
        string Key, string Type, string Default, string Label, string Description, string Rule, bool ReadOnly = false, int? Min = null,
        int? Max = null);
}
