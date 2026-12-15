using Shefaa.Application.Common;
using Shefaa.Application.DTOs.Messaging;

namespace Shefaa.Application.Interfaces;

public interface IMessageService
{
    Task<ApiResponse<IReadOnlyList<ChatMessageDto>>> GetByAppointmentAsync(int appointmentId, string currentUserId, CancellationToken ct = default);
    Task<ApiResponse<ChatMessageDto>> SendAsync(SendMessageRequest request, string currentUserId, CancellationToken ct = default);
    Task<ApiResponse> MarkAppointmentMessagesReadAsync(int appointmentId, string currentUserId, CancellationToken ct = default);
    Task<int> GetUnreadCountAsync(string currentUserId, CancellationToken ct = default);
}
