using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Shefaa.Application.Common;
using Shefaa.Application.DTOs.Appointments;
using Shefaa.Application.DTOs.Notifications;
using Shefaa.Application.Interfaces;
using Shefaa.Domain.Appointments;
using Shefaa.Domain.Enums;
using Shefaa.Domain.Identity;
using Shefaa.Domain.Notifications;
using Shefaa.Domain.Patients;
using Shefaa.Infrastructure.Persistence;

namespace Shefaa.Infrastructure.Services;

public class AppointmentService : IAppointmentService
{
    private readonly ShefaaDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly IRealtimeNotifier _realtime;
    private readonly IAuditLogService _audit;

    public AppointmentService(
        ShefaaDbContext db,
        IHttpContextAccessor http,
        IRealtimeNotifier realtime,
        IAuditLogService audit)
    {
        _db = db;
        _http = http;
        _realtime = realtime;
        _audit = audit;
    }

    private bool IsAdminOrClinicStaff()
    {
        var user = _http.HttpContext?.User;
        if (user == null) return false;
        return user.IsInRole("SystemAdmin") || user.IsInRole("ClinicAdmin") || user.IsInRole("ClinicStaff");
    }

    private async Task<bool> CanAccessAppointmentAsync(Appointment a, string currentUserId, CancellationToken ct)
    {
        if (IsAdminOrClinicStaff()) return true;

        var isPatientOwner = await _db.Patients.AsNoTracking()
            .AnyAsync(p => p.Id == a.PatientId && p.UserId == currentUserId, ct);
        if (isPatientOwner) return true;

        return await _db.Doctors.AsNoTracking()
            .AnyAsync(d => d.Id == a.DoctorId && d.UserId == currentUserId, ct);
    }

    public async Task<PagedResult<AppointmentDto>> GetPagedAsync(int page, int pageSize, AppointmentQueryFilter filter, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _db.Appointments.AsNoTracking()
            .Include(a => a.Patient).ThenInclude(p => p!.User)
            .Include(a => a.Doctor).ThenInclude(d => d!.User)
            .Include(a => a.Doctor).ThenInclude(d => d!.Specialty)
            .Include(a => a.Clinic)
            .AsQueryable();

        // Strict role-based scoping
        if (!string.IsNullOrEmpty(filter.CurrentUserId))
        {
            var role = filter.CurrentUserRole ?? "";
            if (role == "Patient")
            {
                var patientId = await _db.Patients
                    .Where(p => p.UserId == filter.CurrentUserId)
                    .Select(p => (int?)p.Id)
                    .FirstOrDefaultAsync(ct);
                if (patientId == null) return new PagedResult<AppointmentDto> { Page = page, PageSize = pageSize };
                query = query.Where(a => a.PatientId == patientId.Value);
            }
            else if (role == "Doctor")
            {
                var doctorId = await _db.Doctors
                    .Where(d => d.UserId == filter.CurrentUserId)
                    .Select(d => (int?)d.Id)
                    .FirstOrDefaultAsync(ct);
                if (doctorId == null) return new PagedResult<AppointmentDto> { Page = page, PageSize = pageSize };
                query = query.Where(a => a.DoctorId == doctorId.Value);
            }
            else if (role == "ClinicAdmin")
            {
                var ownedClinicIds = await _db.Clinics.AsNoTracking()
                    .Where(c => c.OwnerUserId == filter.CurrentUserId && !c.IsDeleted)
                    .Select(c => c.Id)
                    .ToListAsync(ct);
                if (ownedClinicIds.Count == 0) return new PagedResult<AppointmentDto> { Page = page, PageSize = pageSize };
                query = query.Where(a => ownedClinicIds.Contains(a.ClinicId));
            }
            else if (role == "ClinicStaff")
            {
                var staffClinicIds = await _db.ClinicStaff.AsNoTracking()
                    .Where(s => s.UserId == filter.CurrentUserId && s.IsActive && !s.IsDeleted)
                    .Select(s => s.ClinicId)
                    .ToListAsync(ct);
                if (staffClinicIds.Count == 0) return new PagedResult<AppointmentDto> { Page = page, PageSize = pageSize };
                query = query.Where(a => staffClinicIds.Contains(a.ClinicId));
            }
        }

        if (filter.PatientId.HasValue) query = query.Where(a => a.PatientId == filter.PatientId.Value);
        if (filter.DoctorId.HasValue) query = query.Where(a => a.DoctorId == filter.DoctorId.Value);
        if (filter.ClinicId.HasValue) query = query.Where(a => a.ClinicId == filter.ClinicId.Value);
        if (filter.Status.HasValue) query = query.Where(a => a.Status == filter.Status.Value);
        if (filter.FromDate.HasValue) query = query.Where(a => a.ScheduledStart >= filter.FromDate.Value);
        if (filter.ToDate.HasValue) query = query.Where(a => a.ScheduledStart <= filter.ToDate.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.ScheduledStart)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AppointmentDto
            {
                Id = a.Id,
                ConfirmationCode = a.ConfirmationCode,
                PatientId = a.PatientId,
                PatientName = a.Patient!.User!.FirstName + " " + a.Patient.User.LastName,
                DoctorId = a.DoctorId,
                DoctorName = a.Doctor!.User!.FirstName + " " + a.Doctor.User.LastName,
                DoctorSpecialty = a.Doctor.Specialty!.Name,
                ClinicId = a.ClinicId,
                ClinicName = a.Clinic!.Name,
                ScheduledStart = a.ScheduledStart,
                ScheduledEnd = a.ScheduledEnd,
                ActualStart = a.ActualStart,
                ActualEnd = a.ActualEnd,
                Status = a.Status,
                ReasonForVisit = a.ReasonForVisit,
                PatientNotes = a.PatientNotes,
                DoctorNotes = a.DoctorNotes,
                CancellationReason = a.CancellationReason,
                ConsultationFee = a.ConsultationFee,
                IsPaid = a.IsPaid,
                PaymentMethod = a.PaymentMethod,
                PaymentDate = a.PaymentDate,
                PaymentReference = a.PaymentReference,
                IsWalkIn = a.IsWalkIn,
                QueueNumber = a.QueueNumber,
                CheckedInAt = a.CheckedInAt,
                IsTelemedicine = a.IsTelemedicine,
                TelemedicineUrl = a.TelemedicineUrl
            })
            .ToListAsync(ct);

        return new PagedResult<AppointmentDto> { Items = items, TotalCount = total, Page = page, PageSize = pageSize };
    }

    public async Task<AppointmentDto?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        return await _db.Appointments.AsNoTracking()
            .Where(a => a.Id == id)
            .Select(a => new AppointmentDto
            {
                Id = a.Id,
                ConfirmationCode = a.ConfirmationCode,
                PatientId = a.PatientId,
                PatientName = a.Patient!.User!.FirstName + " " + a.Patient.User.LastName,
                DoctorId = a.DoctorId,
                DoctorName = a.Doctor!.User!.FirstName + " " + a.Doctor.User.LastName,
                DoctorSpecialty = a.Doctor.Specialty!.Name,
                ClinicId = a.ClinicId,
                ClinicName = a.Clinic!.Name,
                ScheduledStart = a.ScheduledStart,
                ScheduledEnd = a.ScheduledEnd,
                ActualStart = a.ActualStart,
                ActualEnd = a.ActualEnd,
                Status = a.Status,
                ReasonForVisit = a.ReasonForVisit,
                PatientNotes = a.PatientNotes,
                DoctorNotes = a.DoctorNotes,
                CancellationReason = a.CancellationReason,
                ConsultationFee = a.ConsultationFee,
                IsPaid = a.IsPaid,
                PaymentMethod = a.PaymentMethod,
                PaymentDate = a.PaymentDate,
                PaymentReference = a.PaymentReference,
                IsWalkIn = a.IsWalkIn,
                QueueNumber = a.QueueNumber,
                CheckedInAt = a.CheckedInAt,
                IsTelemedicine = a.IsTelemedicine,
                TelemedicineUrl = a.TelemedicineUrl
            })
            .FirstOrDefaultAsync(ct);
    }

    public async Task<ApiResponse<AppointmentDto>> CreateAsync(CreateAppointmentRequest request, string currentUserId, CancellationToken ct = default)
    {
        // Resolve patient from current user
        var patient = await _db.Patients.Include(p => p.User)
            .FirstOrDefaultAsync(p => p.UserId == currentUserId, ct);
        if (patient == null)
            return ApiResponse<AppointmentDto>.Fail("Patient profile not found.", "PATIENT_PROFILE_REQUIRED");

        var doctor = await _db.Doctors.Include(d => d.User)
            .FirstOrDefaultAsync(d => d.Id == request.DoctorId && !d.IsDeleted, ct);
        if (doctor == null || !doctor.IsActive || !doctor.IsAvailableForBooking)
            return ApiResponse<AppointmentDto>.Fail("Doctor not available for booking.", "DOCTOR_NOT_AVAILABLE");

        if (!await _db.Clinics.AnyAsync(c => c.Id == request.ClinicId && c.IsActive, ct))
            return ApiResponse<AppointmentDto>.Fail("Clinic not available.", "CLINIC_NOT_FOUND");

        var duration = TimeSpan.FromMinutes(doctor.DefaultAppointmentDurationMinutes ?? 30);
        var startUtc = EnsureUtc(request.ScheduledStart);
        var endUtc = startUtc.Add(duration);

        if (startUtc <= DateTime.UtcNow)
            return ApiResponse<AppointmentDto>.Fail("Appointment time must be in the future.", "INVALID_TIME");

        // Time-off check
        var onTimeOff = await _db.DoctorTimeOffs.AsNoTracking().AnyAsync(t =>
            t.DoctorId == request.DoctorId
            && t.StartAt < endUtc
            && t.EndAt > startUtc, ct);
        if (onTimeOff)
            return ApiResponse<AppointmentDto>.Fail("Doctor is on time off during this slot.", "DOCTOR_ON_TIME_OFF");

        Appointment? appointment = null;
        Notification? doctorNotification = null;
        Notification? patientNotification = null;
        ApiResponse<AppointmentDto>? earlyFailure = null;

        var useTx = _db.Database.IsRelational();
        var strategy = _db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = useTx ? await _db.Database.BeginTransactionAsync(ct) : null;
            try
            {
                // Conflict check inside transaction
                var conflict = await _db.Appointments.AnyAsync(a =>
                    a.DoctorId == request.DoctorId
                    && a.Status != AppointmentStatus.Cancelled
                    && a.Status != AppointmentStatus.NoShow
                    && a.ScheduledStart < endUtc
                    && a.ScheduledEnd > startUtc, ct);
                if (conflict)
                {
                    if (tx != null) await tx.RollbackAsync(ct);
                    earlyFailure = ApiResponse<AppointmentDto>.Fail("This time slot is already booked.", "SLOT_TAKEN");
                    return;
                }

                var confirmationCode = GenerateConfirmationCode();
                appointment = new Appointment
                {
                    PatientId = patient.Id,
                    DoctorId = request.DoctorId,
                    ClinicId = request.ClinicId,
                    ScheduledStart = startUtc,
                    ScheduledEnd = endUtc,
                    Status = AppointmentStatus.Pending,
                    ReasonForVisit = request.ReasonForVisit,
                    PatientNotes = request.PatientNotes,
                    ConsultationFee = doctor.DefaultConsultationFee,
                    PaymentMethod = request.PaymentMethod,
                    IsPaid = false,
                    ConfirmationCode = confirmationCode,
                    IsTelemedicine = request.IsTelemedicine,
                    TelemedicineUrl = request.IsTelemedicine ? $"https://meet.jit.si/Shefaa-{confirmationCode}" : null,
                    CreatedBy = currentUserId
                };
                _db.Appointments.Add(appointment);
                _db.AppointmentStatusHistories.Add(new AppointmentStatusHistory
                {
                    Appointment = appointment,
                    ToStatus = AppointmentStatus.Pending,
                    ChangedBy = currentUserId,
                    Notes = request.IsTelemedicine ? "Telemedicine appointment created." : "Appointment created."
                });

                // Save first so the appointment.Id is assigned, then add notifications referencing it.
                await _db.SaveChangesAsync(ct);

                doctorNotification = new Notification
                {
                    UserId = doctor.UserId,
                    Type = NotificationType.AppointmentCreated,
                    Title = request.IsTelemedicine ? "New telemedicine request" : "New appointment request",
                    Message = $"{patient.User!.FirstName} {patient.User.LastName} booked an appointment on {startUtc:yyyy-MM-dd HH:mm}.",
                    AppointmentId = appointment.Id,
                    SentAt = DateTime.UtcNow
                };
                _db.Notifications.Add(doctorNotification);

                patientNotification = new Notification
                {
                    UserId = currentUserId,
                    Type = NotificationType.AppointmentCreated,
                    Title = "Appointment pending confirmation",
                    Message = $"Your appointment with Dr. {doctor.User!.FirstName} {doctor.User.LastName} is pending confirmation.",
                    AppointmentId = appointment.Id,
                    SentAt = DateTime.UtcNow
                };
                _db.Notifications.Add(patientNotification);

                await _db.SaveChangesAsync(ct);
                if (tx != null) await tx.CommitAsync(ct);
            }
            catch
            {
                if (tx != null) await tx.RollbackAsync(ct);
                throw;
            }
        });

        if (earlyFailure != null) return earlyFailure;

        await PushNotificationAsync(doctorNotification!, ct);
        await PushNotificationAsync(patientNotification!, ct);
        await _audit.LogAsync("Create", "Appointment", appointment!.Id.ToString(), $"Booked with Doctor #{appointment.DoctorId} at Clinic #{appointment.ClinicId}", currentUserId, ct: ct);

        var dto = await GetByIdAsync(appointment.Id, ct);
        return ApiResponse<AppointmentDto>.Ok(dto!, "Appointment created.");
    }

    public async Task<ApiResponse> CancelAsync(int id, string reason, string currentUserId, CancellationToken ct = default)
    {
        var a = await _db.Appointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return ApiResponse.Fail("Appointment not found.", "NOT_FOUND");
        if (!await CanAccessAppointmentAsync(a, currentUserId, ct))
            return ApiResponse.Fail("You are not authorized to cancel this appointment.", "FORBIDDEN");

        if (a.Status == AppointmentStatus.Completed || a.Status == AppointmentStatus.Cancelled)
            return ApiResponse.Fail("Cannot cancel a completed or already-cancelled appointment.", "INVALID_STATE");

        var from = a.Status;
        a.Status = AppointmentStatus.Cancelled;
        a.CancellationReason = reason;
        a.CancelledBy = currentUserId;
        a.CancelledAt = DateTime.UtcNow;
        a.UpdatedAt = DateTime.UtcNow;

        _db.AppointmentStatusHistories.Add(new AppointmentStatusHistory
        {
            AppointmentId = id,
            FromStatus = from,
            ToStatus = AppointmentStatus.Cancelled,
            ChangedBy = currentUserId,
            Notes = reason
        });

        // Notify the other party (doctor or patient)
        var doctorUserId = await _db.Doctors.AsNoTracking().Where(d => d.Id == a.DoctorId).Select(d => d.UserId).FirstOrDefaultAsync(ct);
        var patientUserId = await _db.Patients.AsNoTracking().Where(p => p.Id == a.PatientId).Select(p => p.UserId).FirstOrDefaultAsync(ct);
        var targetUserId = currentUserId == patientUserId ? doctorUserId : patientUserId;
        Notification? cancelNotif = null;
        if (!string.IsNullOrEmpty(targetUserId))
        {
            cancelNotif = new Notification
            {
                UserId = targetUserId,
                Type = NotificationType.AppointmentCancelled,
                Title = "Appointment cancelled",
                Message = $"Appointment #{a.ConfirmationCode} on {a.ScheduledStart:yyyy-MM-dd HH:mm} was cancelled. Reason: {reason}",
                AppointmentId = a.Id,
                SentAt = DateTime.UtcNow
            };
            _db.Notifications.Add(cancelNotif);
        }

        await _db.SaveChangesAsync(ct);
        if (cancelNotif != null) await PushNotificationAsync(cancelNotif, ct);
        await _audit.LogAsync("Cancel", "Appointment", id.ToString(), $"Cancelled: {reason}", currentUserId, ct: ct);
        return ApiResponse.Ok("Appointment cancelled.");
    }

    public async Task<ApiResponse> RescheduleAsync(int id, RescheduleAppointmentRequest request, string currentUserId, CancellationToken ct = default)
    {
        var a = await _db.Appointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return ApiResponse.Fail("Appointment not found.", "NOT_FOUND");
        if (!await CanAccessAppointmentAsync(a, currentUserId, ct))
            return ApiResponse.Fail("You are not authorized to reschedule this appointment.", "FORBIDDEN");

        var doctor = await _db.Doctors.FirstOrDefaultAsync(d => d.Id == a.DoctorId, ct);
        if (doctor == null) return ApiResponse.Fail("Doctor not found.", "NOT_FOUND");

        var duration = a.ScheduledEnd - a.ScheduledStart;
        var newStart = EnsureUtc(request.NewStart);
        var newEnd = newStart.Add(duration);

        if (newStart <= DateTime.UtcNow)
            return ApiResponse.Fail("New appointment time must be in the future.", "INVALID_TIME");

        var onTimeOff = await _db.DoctorTimeOffs.AsNoTracking().AnyAsync(t =>
            t.DoctorId == a.DoctorId
            && t.StartAt < newEnd
            && t.EndAt > newStart, ct);
        if (onTimeOff)
            return ApiResponse.Fail("Doctor is on time off during the requested slot.", "DOCTOR_ON_TIME_OFF");

        var conflict = await _db.Appointments.AnyAsync(x =>
            x.Id != id
            && x.DoctorId == a.DoctorId
            && x.Status != AppointmentStatus.Cancelled
            && x.Status != AppointmentStatus.NoShow
            && x.ScheduledStart < newEnd
            && x.ScheduledEnd > newStart, ct);
        if (conflict) return ApiResponse.Fail("New time slot is already booked.", "SLOT_TAKEN");

        var from = a.Status;
        a.ScheduledStart = newStart;
        a.ScheduledEnd = newEnd;
        a.Status = AppointmentStatus.Rescheduled;
        a.Reminder24hSent = false;
        a.Reminder2hSent = false;
        a.UpdatedAt = DateTime.UtcNow;

        _db.AppointmentStatusHistories.Add(new AppointmentStatusHistory
        {
            AppointmentId = id,
            FromStatus = from,
            ToStatus = AppointmentStatus.Rescheduled,
            ChangedBy = currentUserId,
            Notes = $"Rescheduled to {newStart:yyyy-MM-dd HH:mm}."
        });

        var doctorUserId = await _db.Doctors.AsNoTracking().Where(d => d.Id == a.DoctorId).Select(d => d.UserId).FirstOrDefaultAsync(ct);
        var patientUserId = await _db.Patients.AsNoTracking().Where(p => p.Id == a.PatientId).Select(p => p.UserId).FirstOrDefaultAsync(ct);
        var targetUserId = currentUserId == patientUserId ? doctorUserId : patientUserId;
        Notification? reschedNotif = null;
        if (!string.IsNullOrEmpty(targetUserId))
        {
            reschedNotif = new Notification
            {
                UserId = targetUserId,
                Type = NotificationType.AppointmentRescheduled,
                Title = "Appointment rescheduled",
                Message = $"Appointment #{a.ConfirmationCode} has been moved to {newStart:yyyy-MM-dd HH:mm}.",
                AppointmentId = a.Id,
                SentAt = DateTime.UtcNow
            };
            _db.Notifications.Add(reschedNotif);
        }

        await _db.SaveChangesAsync(ct);
        if (reschedNotif != null) await PushNotificationAsync(reschedNotif, ct);
        await _audit.LogAsync("Reschedule", "Appointment", id.ToString(), $"Rescheduled to {newStart:yyyy-MM-dd HH:mm}", currentUserId, ct: ct);
        return ApiResponse.Ok("Appointment rescheduled.");
    }

    public async Task<ApiResponse> UpdateStatusAsync(int id, AppointmentStatus newStatus, string? notes, string currentUserId, CancellationToken ct = default)
    {
        var a = await _db.Appointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return ApiResponse.Fail("Appointment not found.", "NOT_FOUND");

        if (!IsAdminOrClinicStaff())
        {
            var isDoctorOwner = await _db.Doctors.AsNoTracking()
                .AnyAsync(d => d.Id == a.DoctorId && d.UserId == currentUserId, ct);
            if (!isDoctorOwner)
                return ApiResponse.Fail("Only the assigned doctor or clinic staff can update this appointment's status.", "FORBIDDEN");
        }

        var from = a.Status;
        a.Status = newStatus;
        a.UpdatedAt = DateTime.UtcNow;
        if (newStatus == AppointmentStatus.CheckedIn) a.ActualStart = DateTime.UtcNow;
        if (newStatus == AppointmentStatus.Completed) a.ActualEnd = DateTime.UtcNow;

        _db.AppointmentStatusHistories.Add(new AppointmentStatusHistory
        {
            AppointmentId = id,
            FromStatus = from,
            ToStatus = newStatus,
            ChangedBy = currentUserId,
            Notes = notes
        });

        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("UpdateStatus", "Appointment", id.ToString(), $"Status changed {from} -> {newStatus}", currentUserId, ct: ct);

        // Notify patient on key status transitions
        var patientUserId = await _db.Patients.AsNoTracking()
            .Where(p => p.Id == a.PatientId)
            .Select(p => p.UserId)
            .FirstOrDefaultAsync(ct);
        if (!string.IsNullOrEmpty(patientUserId) && (newStatus == AppointmentStatus.Confirmed || newStatus == AppointmentStatus.InProgress || newStatus == AppointmentStatus.Completed))
        {
            var notif = new Notification
            {
                UserId = patientUserId,
                Type = newStatus == AppointmentStatus.Confirmed ? NotificationType.AppointmentConfirmed : NotificationType.QueueCalled,
                Title = $"Appointment {newStatus}",
                Message = $"Your appointment #{a.ConfirmationCode} status is now {newStatus}.",
                AppointmentId = a.Id,
                SentAt = DateTime.UtcNow
            };
            _db.Notifications.Add(notif);
            await _db.SaveChangesAsync(ct);
            await PushNotificationAsync(notif, ct);
        }

        if (a.QueueNumber.HasValue)
        {
            var summary = await GetQueueAsync(a.ClinicId, a.DoctorId, a.ScheduledStart.Date, ct);
            await _realtime.NotifyQueueUpdatedAsync(a.ClinicId, a.DoctorId, summary, ct);
        }

        return ApiResponse.Ok($"Appointment status updated to {newStatus}.");
    }

    public async Task<ApiResponse<AppointmentDto>> MarkPaidAsync(int id, MarkAppointmentPaidRequest request, string currentUserId, CancellationToken ct = default)
    {
        var a = await _db.Appointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return ApiResponse<AppointmentDto>.Fail("Appointment not found.", "NOT_FOUND");

        // Allowed for the owning patient or clinic staff / admins.
        if (!IsAdminOrClinicStaff())
        {
            var patientUserId = await _db.Patients.AsNoTracking()
                .Where(p => p.Id == a.PatientId)
                .Select(p => p.UserId)
                .FirstOrDefaultAsync(ct);
            if (patientUserId != currentUserId)
                return ApiResponse<AppointmentDto>.Fail("You are not allowed to mark this appointment as paid.", "FORBIDDEN");
        }

        a.PaymentMethod = request.PaymentMethod;
        a.PaymentReference = request.PaymentReference;
        a.PaymentDate = DateTime.UtcNow;
        a.IsPaid = true;
        a.UpdatedAt = DateTime.UtcNow;
        a.UpdatedBy = currentUserId;

        await _db.SaveChangesAsync(ct);

        var dto = await GetByIdAsync(id, ct);
        return ApiResponse<AppointmentDto>.Ok(dto!, $"Payment recorded ({request.PaymentMethod}).");
    }

    public async Task<ApiResponse<AppointmentDto>> CreateWalkInAsync(WalkInAppointmentRequest request, string currentUserId, CancellationToken ct = default)
    {
        var doctor = await _db.Doctors.Include(d => d.User)
            .FirstOrDefaultAsync(d => d.Id == request.DoctorId && !d.IsDeleted, ct);
        if (doctor == null || !doctor.IsActive)
            return ApiResponse<AppointmentDto>.Fail("Doctor not found or inactive.", "DOCTOR_NOT_AVAILABLE");

        if (!await _db.Clinics.AnyAsync(c => c.Id == request.ClinicId && c.IsActive, ct))
            return ApiResponse<AppointmentDto>.Fail("Clinic not found or inactive.", "CLINIC_NOT_FOUND");

        Patient? patient = null;
        if (request.PatientId.HasValue)
        {
            patient = await _db.Patients.Include(p => p.User).FirstOrDefaultAsync(p => p.Id == request.PatientId.Value, ct);
        }
        else if (!string.IsNullOrWhiteSpace(request.PatientPhone))
        {
            var phone = request.PatientPhone.Trim();
            patient = await _db.Patients.Include(p => p.User)
                .FirstOrDefaultAsync(p => p.User != null && p.User.PhoneNumber == phone, ct);
        }

        if (patient == null)
        {
            if (string.IsNullOrWhiteSpace(request.PatientName))
                return ApiResponse<AppointmentDto>.Fail("Either PatientId or PatientName is required for walk-in registration.", "PATIENT_REQUIRED");

            var parts = request.PatientName.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            var firstName = parts[0];
            var lastName = parts.Length > 1 ? parts[1] : "Walk-In";
            var guestEmail = $"walkin_{Guid.NewGuid():N}@shefaa.local";

            var guestUser = new ApplicationUser
            {
                Id = Guid.NewGuid().ToString(),
                UserName = guestEmail,
                NormalizedUserName = guestEmail.ToUpperInvariant(),
                Email = guestEmail,
                NormalizedEmail = guestEmail.ToUpperInvariant(),
                FirstName = firstName,
                LastName = lastName,
                PhoneNumber = request.PatientPhone?.Trim(),
                UserType = UserType.Patient,
                IsActive = true,
                EmailConfirmed = false
            };
            _db.Users.Add(guestUser);

            patient = new Patient
            {
                UserId = guestUser.Id,
                User = guestUser,
                CreatedBy = currentUserId
            };
            _db.Patients.Add(patient);
            await _db.SaveChangesAsync(ct);
        }

        var now = DateTime.UtcNow;
        var dayStart = now.Date;
        var dayEnd = dayStart.AddDays(1);
        var nextQueueNumber = (await _db.Appointments
            .Where(a => a.ClinicId == request.ClinicId
                        && a.DoctorId == request.DoctorId
                        && a.ScheduledStart >= dayStart
                        && a.ScheduledStart < dayEnd
                        && a.QueueNumber != null)
            .MaxAsync(a => a.QueueNumber, ct) ?? 0) + 1;

        var duration = TimeSpan.FromMinutes(doctor.DefaultAppointmentDurationMinutes ?? 30);
        var appointment = new Appointment
        {
            PatientId = patient.Id,
            DoctorId = doctor.Id,
            ClinicId = request.ClinicId,
            ScheduledStart = now,
            ScheduledEnd = now.Add(duration),
            Status = AppointmentStatus.CheckedIn,
            IsWalkIn = true,
            QueueNumber = nextQueueNumber,
            CheckedInAt = now,
            ReasonForVisit = string.IsNullOrWhiteSpace(request.ReasonForVisit) ? "Walk-in consultation" : request.ReasonForVisit.Trim(),
            ConsultationFee = doctor.DefaultConsultationFee,
            PaymentMethod = request.PaymentMethod ?? PaymentMethod.Cash,
            ConfirmationCode = GenerateConfirmationCode(),
            CreatedBy = currentUserId
        };

        _db.Appointments.Add(appointment);
        _db.AppointmentStatusHistories.Add(new AppointmentStatusHistory
        {
            Appointment = appointment,
            ToStatus = AppointmentStatus.CheckedIn,
            ChangedBy = currentUserId,
            Notes = $"Walk-in registered with Queue #{nextQueueNumber}."
        });
        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync("CreateWalkIn", "Appointment", appointment.Id.ToString(), $"Walk-in Queue #{nextQueueNumber} for Doctor #{doctor.Id}", currentUserId, ct: ct);
        var summary = await GetQueueAsync(request.ClinicId, doctor.Id, dayStart, ct);
        await _realtime.NotifyQueueUpdatedAsync(request.ClinicId, doctor.Id, summary, ct);

        var dto = await GetByIdAsync(appointment.Id, ct);
        return ApiResponse<AppointmentDto>.Ok(dto!, $"Walk-in registered as Queue #{nextQueueNumber}.");
    }

    public async Task<ApiResponse<AppointmentDto>> CheckInAsync(int id, string currentUserId, CancellationToken ct = default)
    {
        var a = await _db.Appointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return ApiResponse<AppointmentDto>.Fail("Appointment not found.", "NOT_FOUND");
        if (a.Status == AppointmentStatus.Cancelled || a.Status == AppointmentStatus.Completed)
            return ApiResponse<AppointmentDto>.Fail("Cannot check in a cancelled or completed appointment.", "INVALID_STATE");

        var now = DateTime.UtcNow;
        var dayStart = a.ScheduledStart.Date;
        var dayEnd = dayStart.AddDays(1);

        if (!a.QueueNumber.HasValue)
        {
            a.QueueNumber = (await _db.Appointments
                .Where(x => x.ClinicId == a.ClinicId
                            && x.DoctorId == a.DoctorId
                            && x.ScheduledStart >= dayStart
                            && x.ScheduledStart < dayEnd
                            && x.QueueNumber != null)
                .MaxAsync(x => x.QueueNumber, ct) ?? 0) + 1;
        }

        var from = a.Status;
        a.Status = AppointmentStatus.CheckedIn;
        a.CheckedInAt = now;
        a.UpdatedAt = now;

        _db.AppointmentStatusHistories.Add(new AppointmentStatusHistory
        {
            AppointmentId = a.Id,
            FromStatus = from,
            ToStatus = AppointmentStatus.CheckedIn,
            ChangedBy = currentUserId,
            Notes = $"Checked in as Queue #{a.QueueNumber}."
        });
        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync("CheckIn", "Appointment", a.Id.ToString(), $"Checked in as Queue #{a.QueueNumber}", currentUserId, ct: ct);
        var summary = await GetQueueAsync(a.ClinicId, a.DoctorId, dayStart, ct);
        await _realtime.NotifyQueueUpdatedAsync(a.ClinicId, a.DoctorId, summary, ct);

        var dto = await GetByIdAsync(a.Id, ct);
        return ApiResponse<AppointmentDto>.Ok(dto!, $"Checked in as Queue #{a.QueueNumber}.");
    }

    public async Task<ClinicQueueSummaryDto> GetQueueAsync(int clinicId, int? doctorId, DateTime? date, CancellationToken ct = default)
    {
        var targetDate = (date ?? DateTime.UtcNow).Date;
        var dayEnd = targetDate.AddDays(1);

        var query = _db.Appointments.AsNoTracking()
            .Include(a => a.Patient).ThenInclude(p => p!.User)
            .Include(a => a.Doctor).ThenInclude(d => d!.User)
            .Where(a => a.ClinicId == clinicId
                        && a.ScheduledStart >= targetDate
                        && a.ScheduledStart < dayEnd
                        && a.QueueNumber != null
                        && a.Status != AppointmentStatus.Cancelled);

        if (doctorId.HasValue)
            query = query.Where(a => a.DoctorId == doctorId.Value);

        var entries = await query
            .OrderBy(a => a.QueueNumber)
            .Select(a => new QueueEntryDto
            {
                AppointmentId = a.Id,
                QueueNumber = a.QueueNumber!.Value,
                PatientId = a.PatientId,
                PatientName = a.Patient!.User!.FirstName + " " + a.Patient.User.LastName,
                DoctorId = a.DoctorId,
                DoctorName = a.Doctor!.User!.FirstName + " " + a.Doctor.User.LastName,
                Status = a.Status,
                IsWalkIn = a.IsWalkIn,
                ScheduledStart = a.ScheduledStart,
                CheckedInAt = a.CheckedInAt,
                ReasonForVisit = a.ReasonForVisit
            })
            .ToListAsync(ct);

        return new ClinicQueueSummaryDto
        {
            ClinicId = clinicId,
            DoctorId = doctorId,
            Date = targetDate,
            CurrentlyServing = entries.FirstOrDefault(e => e.Status == AppointmentStatus.InProgress),
            WaitingCount = entries.Count(e => e.Status == AppointmentStatus.CheckedIn),
            CompletedToday = entries.Count(e => e.Status == AppointmentStatus.Completed),
            Entries = entries
        };
    }

    public async Task<ApiResponse<AppointmentDto>> CallNextInQueueAsync(int clinicId, int doctorId, string currentUserId, CancellationToken ct = default)
    {
        var today = DateTime.UtcNow.Date;
        var tomorrow = today.AddDays(1);

        // Complete any currently InProgress appointment for this doctor if desired, or find next CheckedIn
        var next = await _db.Appointments
            .Include(a => a.Patient)
            .Where(a => a.ClinicId == clinicId
                        && a.DoctorId == doctorId
                        && a.ScheduledStart >= today
                        && a.ScheduledStart < tomorrow
                        && a.Status == AppointmentStatus.CheckedIn
                        && a.QueueNumber != null)
            .OrderBy(a => a.QueueNumber)
            .FirstOrDefaultAsync(ct);

        if (next == null)
            return ApiResponse<AppointmentDto>.Fail("No waiting patients in the queue.", "QUEUE_EMPTY");

        next.Status = AppointmentStatus.InProgress;
        next.ActualStart = DateTime.UtcNow;
        next.UpdatedAt = DateTime.UtcNow;

        _db.AppointmentStatusHistories.Add(new AppointmentStatusHistory
        {
            AppointmentId = next.Id,
            FromStatus = AppointmentStatus.CheckedIn,
            ToStatus = AppointmentStatus.InProgress,
            ChangedBy = currentUserId,
            Notes = $"Called from queue (#{next.QueueNumber})."
        });

        var notif = new Notification
        {
            UserId = next.Patient!.UserId,
            Type = NotificationType.QueueCalled,
            Title = $"Queue #{next.QueueNumber} — It's your turn!",
            Message = "Please proceed to the doctor's examination room.",
            AppointmentId = next.Id,
            SentAt = DateTime.UtcNow
        };
        _db.Notifications.Add(notif);
        await _db.SaveChangesAsync(ct);

        await PushNotificationAsync(notif, ct);
        var summary = await GetQueueAsync(clinicId, doctorId, today, ct);
        await _realtime.NotifyQueueUpdatedAsync(clinicId, doctorId, summary, ct);
        await _audit.LogAsync("CallNext", "Appointment", next.Id.ToString(), $"Called Queue #{next.QueueNumber}", currentUserId, ct: ct);

        var dto = await GetByIdAsync(next.Id, ct);
        return ApiResponse<AppointmentDto>.Ok(dto!, $"Now serving Queue #{next.QueueNumber}.");
    }

    private Task PushNotificationAsync(Notification n, CancellationToken ct)
    {
        return _realtime.NotifyUserAsync(n.UserId, new NotificationDto
        {
            Id = n.Id,
            Type = n.Type,
            Title = n.Title,
            Message = n.Message,
            AppointmentId = n.AppointmentId,
            MedicalRecordId = n.MedicalRecordId,
            IsRead = n.IsRead,
            SentAt = n.SentAt,
            CreatedAt = n.CreatedAt
        }, ct);
    }

    private static DateTime EnsureUtc(DateTime dt) =>
        dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };

    private static string GenerateConfirmationCode()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var buffer = new byte[6];
        RandomNumberGenerator.Fill(buffer);
        return new string(buffer.Select(b => chars[b % chars.Length]).ToArray());
    }
}