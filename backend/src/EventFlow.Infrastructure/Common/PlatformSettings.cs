using System.Text.Json;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Common;

/// <summary>Reads platform settings from <c>system_settings</c>.</summary>
public sealed class PlatformSettings(EventFlowDbContext db)
{
    public const string FallbackCurrency = "LKR";
    public const string PlatformNameKey = "platform.name";
    public const string ContactEmailKey = "contact.email";
    public const string ReminderHoursKey = "approvals.reminder_hours";
    public const string EmailEnabledKey = "notifications.email_enabled";
    public const string DefaultPlatformName = "EventFlow AI";

    /// <summary>The stored value of a key (an administrator's choice, see SettingsService), or null when unset or unreadable.</summary>
    public async Task<T?> ValueAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        var json = await db.SystemSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);
        if (json is null)
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    /// <summary>The platform default currency (Q1: LKR). All ticket prices use it for now.</summary>
    public async Task<string> DefaultCurrencyAsync(CancellationToken cancellationToken = default)
    {
        var json = await db.SystemSettings.AsNoTracking()
            .Where(s => s.Key == ReferenceData.DefaultCurrencyKey).Select(s => s.Value).FirstOrDefaultAsync(cancellationToken);
        if (json is null)
        {
            return FallbackCurrency;
        }

        try
        {
            return JsonSerializer.Deserialize<string>(json) is { Length: 3 } currency ? currency : FallbackCurrency;
        }
        catch (JsonException)
        {
            return FallbackCurrency;
        }
    }
}
