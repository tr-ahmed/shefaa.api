using System.ComponentModel.DataAnnotations;

namespace Shefaa.Application.DTOs.Messaging;

public class ChatMessageDto
{
    public int Id { get; set; }
    public int AppointmentId { get; set; }
    public string SenderUserId { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string SenderRole { get; set; } = string.Empty;
    public string ReceiverUserId { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class SendMessageRequest
{
    [Required]
    public int AppointmentId { get; set; }

    [Required, MaxLength(4000)]
    public string Content { get; set; } = string.Empty;
}
