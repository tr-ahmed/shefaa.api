using Microsoft.EntityFrameworkCore;
using Shefaa.Application.Common;
using Shefaa.Application.DTOs.Messaging;
using Shefaa.Application.DTOs.Notifications;
using Shefaa.Application.Interfaces;
using Shefaa.Domain.Enums;
using Shefaa.Domain.Messaging;
using Shefaa.Domain.Notifications;
using Shefaa.Infrastructure.Persistence;

namespace Shefaa.Infrastructure.Services;

public class MessageService : IMessageService
{
    private readonly ShefaaDbContext _db;
    private readonly IRealtimeNotifier _realtime;

    public MessageService(ShefaaDbContext db, IRealtimeNotifier realtime)
    {
        _db = db;
        _realtime = realtime;
    }

    public async Task<ApiResponse<IReadOnlyList<ChatMessageDto>>> GetByAppointmentAsync(int appointmentId, string currentUserId, CancellationToken ct = default)
    {
        var appt = await _db.Appointments.AsNoTracking()
            .Include(a => a.Patient)
            .Include(a => a.Doctor)
            .FirstOrDefaultAsync(a => a.Id == appointmentId, ct);

        if (appt == null)
            return ApiResponse<IReadOnlyList<ChatMessageDto>>.Fail("Appointment not found.", "NOT_FOUND");

        var isParticipant = appt.Patient?.UserId == currentUserId || appt.Doctor?.UserId == currentUserId;
        if (!isParticipant)
            return ApiResponse<IReadOnlyList<ChatMessageDto>>.Fail("Only the appointment's patient and doctor can view messages.", "FORBIDDEN");

        var messages = await _db.ChatMessages.AsNoTracking()
            .Where(m => m.AppointmentId == appointmentId)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new ChatMessageDto
            {
                Id = m.Id,
                AppointmentId = m.AppointmentId,
                SenderUserId = m.SenderUserId,
                SenderName = m.SenderName,
                SenderRole = m.SenderRole,
                ReceiverUserId = m.ReceiverUserId,
                Content = m.Content,
                IsRead = m.IsRead,
                ReadAt = m.ReadAt,
                CreatedAt = m.CreatedAt
            })
            .ToListAsync(ct);

        return ApiResponse<IReadOnlyList<ChatMessageDto>>.Ok(messages);
    }

    public async Task<ApiResponse<ChatMessageDto>> SendAsync(SendMessageRequest request, string currentUserId, CancellationToken ct = default)
    {
        var trimmed = request.Content?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return ApiResponse<ChatMessageDto>.Fail("Message content cannot be empty.", "EMPTY_MESSAGE");

        var appt = await _db.Appointments
            .Include(a => a.Patient).ThenInclude(p => p!.User)
            .Include(a => a.Doctor).ThenInclude(d => d!.User)
            .FirstOrDefaultAsync(a => a.Id == request.AppointmentId, ct);

        if (appt == null)
            return ApiResponse<ChatMessageDto>.Fail("Appointment not found.", "NOT_FOUND");

        string receiverUserId;
        string senderName;
        string senderRole;

        if (appt.Patient?.UserId == currentUserId)
        {
            receiverUserId = appt.Doctor!.UserId;
            senderName = $"{appt.Patient.User!.FirstName} {appt.Patient.User.LastName}".Trim();
            senderRole = "Patient";
        }
        else if (appt.Doctor?.UserId == currentUserId)
        {
            receiverUserId = appt.Patient!.UserId;
            senderName = $"Dr. {appt.Doctor.User!.FirstName} {appt.Doctor.User.LastName}".Trim();
            senderRole = "Doctor";
        }
        else
        {
            return ApiResponse<ChatMessageDto>.Fail("You are not a participant of this appointment.", "FORBIDDEN");
        }

        var entity = new ChatMessage
        {
            AppointmentId = appt.Id,
            SenderUserId = currentUserId,
            SenderName = senderName,
            SenderRole = senderRole,
            ReceiverUserId = receiverUserId,
            Content = trimmed,
            IsRead = false,
            CreatedAt = DateTime.UtcNow
        };
        _db.ChatMessages.Add(entity);

        var notification = new Notification
        {
            UserId = receiverUserId,
            Type = NotificationType.NewMessage,
            Title = $"New message from {senderName}",
            Message = trimmed.Length > 120 ? trimmed[..120] + "..." : trimmed,
            AppointmentId = appt.Id,
            SentAt = DateTime.UtcNow
        };
        _db.Notifications.Add(notification);

        await _db.SaveChangesAsync(ct);

        var dto = new ChatMessageDto
        {
            Id = entity.Id,
            AppointmentId = entity.AppointmentId,
            SenderUserId = entity.SenderUserId,
            SenderName = entity.SenderName,
            SenderRole = entity.SenderRole,
            ReceiverUserId = entity.ReceiverUserId,
            Content = entity.Content,
            IsRead = entity.IsRead,
            ReadAt = entity.ReadAt,
            CreatedAt = entity.CreatedAt
        };

        await _realtime.SendChatMessageAsync(receiverUserId, dto, ct);
        await _realtime.NotifyUserAsync(receiverUserId, new NotificationDto
        {
            Id = notification.Id,
            Type = notification.Type,
            Title = notification.Title,
            Message = notification.Message,
            AppointmentId = notification.AppointmentId,
            IsRead = false,
            SentAt = notification.SentAt,
            CreatedAt = notification.CreatedAt
        }, ct);

        return ApiResponse<ChatMessageDto>.Ok(dto, "Message sent.");
    }

    public async Task<ApiResponse> MarkAppointmentMessagesReadAsync(int appointmentId, string currentUserId, CancellationToken ct = default)
    {
        var unread = await _db.ChatMessages
            .Where(m => m.AppointmentId == appointmentId && m.ReceiverUserId == currentUserId && !m.IsRead)
            .ToListAsync(ct);

        if (unread.Count > 0)
        {
            var now = DateTime.UtcNow;
            foreach (var m in unread)
            {
                m.IsRead = true;
                m.ReadAt = now;
            }
            await _db.SaveChangesAsync(ct);
        }

        return ApiResponse.Ok($"{unread.Count} messages marked as read.");
    }

    public Task<int> GetUnreadCountAsync(string currentUserId, CancellationToken ct = default)
        => _db.ChatMessages.CountAsync(m => m.ReceiverUserId == currentUserId && !m.IsRead, ct);
}
