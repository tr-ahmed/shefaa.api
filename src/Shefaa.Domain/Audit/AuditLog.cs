using Shefaa.Domain.Common;

namespace Shefaa.Domain.Audit;

/// <summary>
/// Immutable audit trail entry for sensitive clinical and administrative actions.
/// </summary>
public class AuditLog : BaseEntity
{
    public string? UserId { get; set; }
    public string? UserEmail { get; set; }
    public string? UserRole { get; set; }

    /// <summary>Action verb: Read, Create, Update, Delete, Upload, Download, Login, Approve, Reject, CheckIn, etc.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Target domain entity name: MedicalRecord, Attachment, Appointment, User, Clinic, etc.</summary>
    public string EntityName { get; set; } = string.Empty;

    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
}
