using Shefaa.Domain.Appointments;
using Shefaa.Domain.Common;

namespace Shefaa.Domain.Messaging;

/// <summary>
/// Direct message exchanged between a patient and doctor within the context of an appointment.
/// </summary>
public class ChatMessage : BaseEntity
{
    public int AppointmentId { get; set; }
    public Appointment? Appointment { get; set; }

    public string SenderUserId { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string SenderRole { get; set; } = string.Empty;

    public string ReceiverUserId { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
}
