using System.Net;
using EventFlow.Infrastructure.Common;

namespace EventFlow.Infrastructure.Notifications;

/// <summary>
/// Plain-text and HTML e-mails for notifications: one layout, the notification's title and body, and a link into the
/// web app. Every value is HTML-encoded; no images, scripts or tracking. Links are absolute from <c>App:PublicWebUrl</c>.
/// </summary>
public static class EmailTemplates
{
    public static EmailMessage Render(string to, string title, string body, string? link, string webBaseUrl,
        string platformName = PlatformSettings.DefaultPlatformName, string? contactEmail = null)
    {
        var url = AbsoluteLink(link, webBaseUrl);
        var footer = $"You receive this because of your notification settings in {platformName}. " +
                     "Change them under Profile → Notifications." +
                     (string.IsNullOrWhiteSpace(contactEmail) ? "" : $" Questions? Write to {contactEmail}.");
        var text = url is null
            ? $"{title}\n\n{body}\n\n--\n{footer}\n"
            : $"{title}\n\n{body}\n\nOpen in EventFlow AI: {url}\n\n--\n{footer}\n";

        var button = url is null
            ? ""
            : $"""<p><a href="{WebUtility.HtmlEncode(url)}" style="display:inline-block;padding:10px 16px;background:#4f46e5;color:#ffffff;text-decoration:none;border-radius:6px">Open in EventFlow AI</a></p>""";
        var html = $"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><title>{WebUtility.HtmlEncode(title)}</title></head>
            <body style="font-family:Arial,Helvetica,sans-serif;color:#111827;line-height:1.5;margin:0;padding:24px">
            <h1 style="font-size:20px;margin:0 0 12px">{WebUtility.HtmlEncode(title)}</h1>
            <p>{WebUtility.HtmlEncode(body)}</p>
            {button}
            <hr style="border:none;border-top:1px solid #e5e7eb;margin:24px 0">
            <p style="font-size:12px;color:#6b7280">{WebUtility.HtmlEncode(footer)}</p>
            </body></html>
            """;
        return new EmailMessage(to, title, text, html);
    }

    /// <summary>Only app-relative paths become links (no open redirects through a stored link).</summary>
    internal static string? AbsoluteLink(string? link, string webBaseUrl) =>
        link is { Length: > 1 } && link[0] == '/' && link[1] != '/' && !string.IsNullOrWhiteSpace(webBaseUrl)
            ? webBaseUrl.TrimEnd('/') + link
            : null;
}
