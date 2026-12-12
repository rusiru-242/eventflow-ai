using System.Text.Json;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Common;

/// <summary>Reads platform settings from <c>system_settings</c>.</summary>
public sealed class PlatformSettings(EventFlowDbContext db)
{
    public const string FallbackCurrency = "LKR";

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
