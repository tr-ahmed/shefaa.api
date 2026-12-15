using Microsoft.AspNetCore.SignalR;
using Shefaa.Api.Hubs;
using Shefaa.Application.DTOs.Messaging;
using Shefaa.Application.DTOs.Notifications;
using Shefaa.Application.Interfaces;

namespace Shefaa.Api.Services;

public class SignalRRealtimeNotifier : IRealtimeNotifier
{
    private readonly IHubContext<NotificationHub> _hub;

    public SignalRRealtimeNotifier(IHubContext<NotificationHub> hub) => _hub = hub;

    public Task NotifyUserAsync(string userId, NotificationDto notification, CancellationToken ct = default)
        => _hub.Clients.Group($"user:{userId}").SendAsync("ReceiveNotification", notification, ct);

    public Task SendChatMessageAsync(string userId, ChatMessageDto message, CancellationToken ct = default)
        => _hub.Clients.Group($"user:{userId}").SendAsync("ReceiveChatMessage", message, ct);

    public Task NotifyQueueUpdatedAsync(int clinicId, int doctorId, object queueSummary, CancellationToken ct = default)
        => _hub.Clients.Group($"clinic-queue:{clinicId}").SendAsync("QueueUpdated", new { clinicId, doctorId, summary = queueSummary }, ct);
}
