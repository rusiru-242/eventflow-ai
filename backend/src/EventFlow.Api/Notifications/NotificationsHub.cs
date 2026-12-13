using System.Security.Claims;
using EventFlow.Application.Authorization;
using EventFlow.Infrastructure.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace EventFlow.Api.Notifications;

/// <summary>
/// Live notifications (<c>/hubs/notifications</c>). Server → client only: <c>notificationCreated</c> (a
/// <see cref="NotificationResponse"/>) and <c>unreadCountChanged</c> (<c>{ unread }</c>). Clients cannot call any hub
/// method. Each connection joins only its own user's group, so a user receives only their own notifications.
/// Authentication: the JWT access token, sent as <c>access_token</c> in the query string (WebSockets cannot send
/// headers); that is accepted for this path only (see AuthenticationSetup).
/// </summary>
[Authorize]
public sealed class NotificationsHub : Hub
{
    public const string Path = "/hubs/notifications";
    public const string NotificationCreated = "notificationCreated";
    public const string UnreadCountChanged = "unreadCountChanged";

    public static string Group(Guid userId) => $"user:{userId:N}";

    public override async Task OnConnectedAsync()
    {
        if (!Guid.TryParse(Context.User?.FindFirstValue(AuthClaims.Subject), out var userId))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, Group(userId));
        await base.OnConnectedAsync();
    }
}

/// <summary>Pushes notifications through the hub to the user's group (every open tab and device of that user).</summary>
internal sealed class SignalRNotificationPublisher(IHubContext<NotificationsHub> hub) : INotificationPublisher
{
    public async Task NotificationCreatedAsync(Guid userId, NotificationResponse notification, int unread, CancellationToken cancellationToken)
    {
        var group = hub.Clients.Group(NotificationsHub.Group(userId));
        await group.SendAsync(NotificationsHub.NotificationCreated, notification, cancellationToken);
        await group.SendAsync(NotificationsHub.UnreadCountChanged, new UnreadCountResponse(unread), cancellationToken);
    }

    public Task UnreadCountChangedAsync(Guid userId, int unread, CancellationToken cancellationToken) =>
        hub.Clients.Group(NotificationsHub.Group(userId))
            .SendAsync(NotificationsHub.UnreadCountChanged, new UnreadCountResponse(unread), cancellationToken);
}
