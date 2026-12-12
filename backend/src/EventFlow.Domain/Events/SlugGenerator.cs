using System.Globalization;
using System.Text;

namespace EventFlow.Domain.Events;

/// <summary>URL slugs that satisfy the database check <c>^[a-z0-9]+(-[a-z0-9]+)*$</c>.</summary>
public static class SlugGenerator
{
    public const int MaxLength = 200;

    /// <summary>
    /// Lower-case ASCII letters and digits separated by single hyphens; accents are removed, everything else becomes
    /// a separator. Text with no usable characters gives <paramref name="fallback"/>.
    /// </summary>
    public static string From(string? text, string fallback = "event", int maxLength = 150)
    {
        var builder = new StringBuilder();
        var pendingHyphen = false;
        foreach (var ch in (text ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            var lower = char.ToLowerInvariant(ch);
            if (lower is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                if (pendingHyphen && builder.Length > 0)
                {
                    builder.Append('-');
                }

                pendingHyphen = false;
                builder.Append(lower);
                if (builder.Length >= maxLength)
                {
                    break;
                }
            }
            else
            {
                pendingHyphen = true;
            }
        }

        var slug = builder.ToString().Trim('-');
        return slug.Length == 0 ? fallback : slug;
    }

    /// <summary><c>base</c>, then <c>base-2</c>, <c>base-3</c>, …</summary>
    public static string WithSuffix(string baseSlug, int attempt) =>
        attempt <= 1 ? baseSlug : $"{baseSlug}-{attempt.ToString(CultureInfo.InvariantCulture)}";

    public static bool IsValid(string? slug)
    {
        if (string.IsNullOrEmpty(slug) || slug.Length > MaxLength || slug[0] == '-' || slug[^1] == '-')
        {
            return false;
        }

        var previousHyphen = false;
        foreach (var ch in slug)
        {
            var hyphen = ch == '-';
            if (!(hyphen || ch is (>= 'a' and <= 'z') or (>= '0' and <= '9')) || (hyphen && previousHyphen))
            {
                return false;
            }

            previousHyphen = hyphen;
        }

        return true;
    }
}
