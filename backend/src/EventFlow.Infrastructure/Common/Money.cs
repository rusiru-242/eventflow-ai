using System.Globalization;

namespace EventFlow.Infrastructure.Common;

/// <summary>
/// Money in API contracts is a string with exactly two decimals (e.g. <c>"1500.00"</c>) next to an ISO 4217
/// currency: never a JSON float (docs/API_DOCUMENTATION.md "Conventions").
/// </summary>
public static class Money
{
    public const string Pattern = @"^\d{1,12}(\.\d{1,2})?$";

    public static string Format(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    public static bool TryParse(string? text, out decimal amount)
    {
        amount = 0;
        return text is not null &&
               System.Text.RegularExpressions.Regex.IsMatch(text, Pattern, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(100)) &&
               decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }
}
