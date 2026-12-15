using Shefaa.Application.DTOs.Messaging;
using Shefaa.Application.DTOs.Notifications;
using Shefaa.Application.Interfaces;

namespace Shefaa.Infrastructure.Services;

/// <summary>
/// No-op realtime notifier fallback (used in unit tests or headless environments).
/// </summary>
public class NoOpRealtimeNotifier : IRealtimeNotifier
{
    public Task NotifyUserAsync(string userId, NotificationDto notification, CancellationToken ct = default) => Task.CompletedTask;
    public Task SendChatMessageAsync(string userId, ChatMessageDto message, CancellationToken ct = default) => Task.CompletedTask;
    public Task NotifyQueueUpdatedAsync(int clinicId, int doctorId, object queueSummary, CancellationToken ct = default) => Task.CompletedTask;
}
