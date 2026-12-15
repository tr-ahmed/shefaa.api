using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shefaa.Application.Common;
using Shefaa.Application.DTOs.MedicalRecords;
using Shefaa.Application.Interfaces;
using Shefaa.Domain.MedicalRecords;
using Shefaa.Infrastructure.Persistence;

namespace Shefaa.Infrastructure.Services;

public class AttachmentService : IAttachmentService
{
    private readonly ShefaaDbContext _db;
    private readonly IFileStorageService _storage;
    private readonly IAuditLogService _audit;
    private readonly ILogger<AttachmentService> _logger;

    private static readonly Dictionary<string, string> AllowedMimeByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".doc"] = "application/msword",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".txt"] = "text/plain",
        [".csv"] = "text/csv"
    };
    private const long MaxFileSize = 10 * 1024 * 1024;

    public AttachmentService(
        ShefaaDbContext db,
        IFileStorageService storage,
        IAuditLogService audit,
        ILogger<AttachmentService> logger)
    {
        _db = db;
        _storage = storage;
        _audit = audit;
        _logger = logger;
    }

    public async Task<ApiResponse<AttachmentDto>> UploadAsync(
        int medicalRecordId,
        Stream fileStream,
        string fileName,
        string contentType,
        long fileSize,
        string? description,
        string currentUserId,
        CancellationToken ct = default)
    {
        if (fileStream == null || fileSize == 0)
            return ApiResponse<AttachmentDto>.Fail("No file uploaded.", "EMPTY_FILE");

        if (fileSize > MaxFileSize)
            return ApiResponse<AttachmentDto>.Fail($"File exceeds max size of {MaxFileSize / 1024 / 1024} MB.", "FILE_TOO_LARGE");

        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(ext) || !AllowedMimeByExtension.TryGetValue(ext, out var safeContentType))
            return ApiResponse<AttachmentDto>.Fail($"Extension '{ext}' is not allowed.", "INVALID_EXTENSION");

        var record = await _db.MedicalRecords
            .Include(r => r.Doctor)
            .Include(r => r.Patient)
            .FirstOrDefaultAsync(r => r.Id == medicalRecordId, ct);
        if (record == null)
            return ApiResponse<AttachmentDto>.Fail("Medical record not found.", "NOT_FOUND");

        var isDoctorOwner = record.Doctor?.UserId == currentUserId;
        var isPatientOwner = record.Patient?.UserId == currentUserId;
        if (!isDoctorOwner && !isPatientOwner)
            return ApiResponse<AttachmentDto>.Fail("Only the record's doctor or patient can upload attachments.", "FORBIDDEN");

        var safeOriginalName = Path.GetFileName(fileName);
        var storageKey = await _storage.SaveAsync(fileStream, safeOriginalName, safeContentType, ct);

        var attachment = new Attachment
        {
            MedicalRecordId = medicalRecordId,
            FileName = safeOriginalName,
            FileUrl = storageKey,
            ContentType = safeContentType,
            FileSize = fileSize,
            Description = description,
            UploadedByUserId = currentUserId,
            UploadedByRole = isDoctorOwner ? "Doctor" : "Patient",
            StorageProvider = _storage.ProviderName
        };
        _db.Attachments.Add(attachment);
        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync("Upload", "Attachment", attachment.Id.ToString(), $"Uploaded '{safeOriginalName}' ({attachment.UploadedByRole}) to MedicalRecord #{medicalRecordId}", currentUserId, ct: ct);

        var dto = new AttachmentDto
        {
            Id = attachment.Id,
            FileName = attachment.FileName,
            FileUrl = $"/api/attachments/{attachment.Id}/download",
            ContentType = attachment.ContentType,
            FileSize = attachment.FileSize,
            Description = attachment.Description
        };
        return ApiResponse<AttachmentDto>.Ok(dto, "File uploaded.");
    }

    public async Task<ApiResponse> DeleteAsync(int attachmentId, string currentUserId, CancellationToken ct = default)
    {
        var a = await _db.Attachments
            .Include(x => x.MedicalRecord).ThenInclude(r => r!.Doctor)
            .FirstOrDefaultAsync(x => x.Id == attachmentId, ct);
        if (a == null) return ApiResponse.Fail("Attachment not found.", "NOT_FOUND");

        var isDoctorOwner = a.MedicalRecord?.Doctor?.UserId == currentUserId;
        var isUploader = !string.IsNullOrEmpty(a.UploadedByUserId) && a.UploadedByUserId == currentUserId;
        if (!isDoctorOwner && !isUploader)
            return ApiResponse.Fail("Forbidden.", "FORBIDDEN");

        try
        {
            await _storage.DeleteAsync(a.FileUrl, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete stored attachment file for attachment {AttachmentId}", attachmentId);
        }

        a.IsDeleted = true;
        a.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync("Delete", "Attachment", attachmentId.ToString(), $"Deleted '{a.FileName}'", currentUserId, ct: ct);
        return ApiResponse.Ok("Attachment deleted.");
    }

    public async Task<(byte[] Bytes, string ContentType, string FileName)?> DownloadAsync(int attachmentId, CancellationToken ct = default)
    {
        var a = await _db.Attachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == attachmentId, ct);
        if (a == null) return null;

        await using var stream = await _storage.OpenReadAsync(a.FileUrl, ct);
        if (stream == null) return null;

        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        var ext = Path.GetExtension(a.FileName);
        var safeMime = AllowedMimeByExtension.GetValueOrDefault(ext, "application/octet-stream");
        return (ms.ToArray(), safeMime, Path.GetFileName(a.FileName));
    }
}
