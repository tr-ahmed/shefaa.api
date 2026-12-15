using Shefaa.Application.DTOs.Messaging;
using Shefaa.Application.DTOs.Notifications;

namespace Shefaa.Application.Interfaces;

/// <summary>
/// Real-time push channel (implemented via SignalR Hub in Shefaa.Api).
/// </summary>
public interface IRealtimeNotifier
{
    Task NotifyUserAsync(string userId, NotificationDto notification, CancellationToken ct = default);
    Task SendChatMessageAsync(string userId, ChatMessageDto message, CancellationToken ct = default);
    Task NotifyQueueUpdatedAsync(int clinicId, int doctorId, object queueSummary, CancellationToken ct = default);
}
