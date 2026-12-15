using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shefaa.Application.DTOs.Appointments;
using Shefaa.Application.DTOs.Messaging;
using Shefaa.Application.Interfaces;
using Shefaa.Domain.Appointments;
using Shefaa.Domain.Clinics;
using Shefaa.Domain.Doctors;
using Shefaa.Domain.Enums;
using Shefaa.Domain.Identity;
using Shefaa.Domain.MedicalRecords;
using Shefaa.Domain.Patients;
using Shefaa.Domain.Specialties;
using Shefaa.Infrastructure.Persistence;
using Shefaa.Infrastructure.Services;
using Xunit;

namespace Shefaa.Tests;

public class CoreFeatureTests
{
    private static ShefaaDbContext CreateDb(string name)
    {
        var opts = new DbContextOptionsBuilder<ShefaaDbContext>()
            .UseInMemoryDatabase(name)
            .Options;
        return new ShefaaDbContext(opts);
    }

    private sealed class InMemoryFileStorage : IFileStorageService
    {
        private readonly Dictionary<string, byte[]> _store = new();
        public string ProviderName => "InMemory";

        public async Task<string> SaveAsync(Stream stream, string fileName, string contentType, CancellationToken ct = default)
        {
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, ct);
            var key = $"{Guid.NewGuid():N}_{fileName}";
            _store[key] = ms.ToArray();
            return key;
        }

        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct = default)
        {
            if (!_store.TryGetValue(storageKey, out var bytes))
                return Task.FromResult<Stream?>(null);
            return Task.FromResult<Stream?>(new MemoryStream(bytes));
        }

        public Task DeleteAsync(string storageKey, CancellationToken ct = default)
        {
            _store.Remove(storageKey);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeEmailService : IEmailService
    {
        public List<(string To, string Subject)> Sent { get; } = new();
        public Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
        {
            Sent.Add((to, subject));
            return Task.CompletedTask;
        }
        public Task SendPasswordResetAsync(string to, string resetLink, CancellationToken ct = default)
            => SendAsync(to, "Reset", resetLink, ct);
        public Task SendEmailVerificationAsync(string to, string verificationLink, CancellationToken ct = default)
            => SendAsync(to, "Verify", verificationLink, ct);
        public Task SendTwoFactorCodeAsync(string to, string code, CancellationToken ct = default)
            => SendAsync(to, "2FA", code, ct);
        public Task SendAppointmentConfirmationAsync(string to, string patientName, string doctorName, DateTime scheduledStart, string clinicName, string confirmationCode, CancellationToken ct = default)
            => SendAsync(to, "Confirm", confirmationCode, ct);
        public Task SendAppointmentReminderAsync(string to, string patientName, string doctorName, DateTime scheduledStart, string clinicName, int hoursBefore, CancellationToken ct = default)
            => SendAsync(to, $"Reminder-{hoursBefore}h", clinicName, ct);
    }

    private static async Task<(ApplicationUser PatientUser, Patient Patient, ApplicationUser DoctorUser, Doctor Doctor, Clinic Clinic)> SeedCoreAsync(ShefaaDbContext db)
    {
        var spec = new Specialty { Name = "Cardiology", IsActive = true };
        db.Specialties.Add(spec);

        var patientUser = new ApplicationUser { Id = "pat-1", Email = "patient@test.local", UserName = "patient@test.local", FirstName = "Omar", LastName = "Ali", UserType = UserType.Patient, IsActive = true };
        var doctorUser = new ApplicationUser { Id = "doc-1", Email = "doctor@test.local", UserName = "doctor@test.local", FirstName = "Sara", LastName = "Hassan", UserType = UserType.Doctor, IsActive = true };
        db.Users.AddRange(patientUser, doctorUser);

        var patient = new Patient { UserId = patientUser.Id, User = patientUser };
        var doctor = new Doctor { UserId = doctorUser.Id, User = doctorUser, Specialty = spec, IsActive = true, IsAvailableForBooking = true, DefaultAppointmentDurationMinutes = 30, DefaultConsultationFee = 300 };
        var clinic = new Clinic { Name = "Shefaa Heart Center", Address = "Cairo", City = "Cairo", IsActive = true };
        db.Patients.Add(patient);
        db.Doctors.Add(doctor);
        db.Clinics.Add(clinic);
        await db.SaveChangesAsync();

        return (patientUser, patient, doctorUser, doctor, clinic);
    }

    [Fact]
    public async Task TelemedicineAppointment_GeneratesJitsiUrl_AndRejectsConflicts()
    {
        await using var db = CreateDb(nameof(TelemedicineAppointment_GeneratesJitsiUrl_AndRejectsConflicts));
        var (patientUser, _, _, doctor, clinic) = await SeedCoreAsync(db);
        var http = new HttpContextAccessor();
        var audit = new AuditLogService(db, http);
        var svc = new AppointmentService(db, http, new NoOpRealtimeNotifier(), audit);

        var slot = DateTime.UtcNow.AddDays(1);
        var res = await svc.CreateAsync(new CreateAppointmentRequest
        {
            DoctorId = doctor.Id,
            ClinicId = clinic.Id,
            ScheduledStart = slot,
            IsTelemedicine = true,
            ReasonForVisit = "Follow up"
        }, patientUser.Id);

        Assert.True(res.Success);
        Assert.True(res.Data!.IsTelemedicine);
        Assert.StartsWith("https://meet.jit.si/Shefaa-", res.Data.TelemedicineUrl);

        // Same slot must conflict
        var conflict = await svc.CreateAsync(new CreateAppointmentRequest
        {
            DoctorId = doctor.Id,
            ClinicId = clinic.Id,
            ScheduledStart = slot
        }, patientUser.Id);

        Assert.False(conflict.Success);
    }

    [Fact]
    public async Task WalkInAndQueueManagement_AssignsSequentialNumbers_AndCallsNext()
    {
        await using var db = CreateDb(nameof(WalkInAndQueueManagement_AssignsSequentialNumbers_AndCallsNext));
        var (_, patient, doctorUser, doctor, clinic) = await SeedCoreAsync(db);
        var http = new HttpContextAccessor();
        var audit = new AuditLogService(db, http);
        var svc = new AppointmentService(db, http, new NoOpRealtimeNotifier(), audit);

        var w1 = await svc.CreateWalkInAsync(new WalkInAppointmentRequest
        {
            ClinicId = clinic.Id,
            DoctorId = doctor.Id,
            PatientId = patient.Id,
            ReasonForVisit = "Chest pain"
        }, "staff-1");

        var w2 = await svc.CreateWalkInAsync(new WalkInAppointmentRequest
        {
            ClinicId = clinic.Id,
            DoctorId = doctor.Id,
            PatientName = "Ahmed Walkin",
            PatientPhone = "01000000001"
        }, "staff-1");

        Assert.True(w1.Success);
        Assert.True(w2.Success);
        Assert.Equal(1, w1.Data!.QueueNumber);
        Assert.Equal(2, w2.Data!.QueueNumber);

        var queue = await svc.GetQueueAsync(clinic.Id, doctor.Id, DateTime.UtcNow.Date);
        Assert.Equal(2, queue.WaitingCount);
        Assert.Null(queue.CurrentlyServing);

        var called = await svc.CallNextInQueueAsync(clinic.Id, doctor.Id, doctorUser.Id);
        Assert.True(called.Success);
        Assert.Equal(AppointmentStatus.InProgress, called.Data!.Status);
        Assert.Equal(1, called.Data.QueueNumber);

        var updatedQueue = await svc.GetQueueAsync(clinic.Id, doctor.Id, DateTime.UtcNow.Date);
        Assert.Equal(1, updatedQueue.WaitingCount);
        Assert.NotNull(updatedQueue.CurrentlyServing);
        Assert.Equal(1, updatedQueue.CurrentlyServing!.QueueNumber);
    }

    [Fact]
    public async Task PatientAndDoctor_CanUploadAttachments_AndAuditLogRecordsIt()
    {
        await using var db = CreateDb(nameof(PatientAndDoctor_CanUploadAttachments_AndAuditLogRecordsIt));
        var (patientUser, patient, doctorUser, doctor, clinic) = await SeedCoreAsync(db);

        var appt = new Appointment
        {
            PatientId = patient.Id,
            DoctorId = doctor.Id,
            ClinicId = clinic.Id,
            ScheduledStart = DateTime.UtcNow.AddHours(-1),
            ScheduledEnd = DateTime.UtcNow,
            Status = AppointmentStatus.Completed,
            ConfirmationCode = "ABC123"
        };
        db.Appointments.Add(appt);
        await db.SaveChangesAsync();

        var record = new MedicalRecord
        {
            AppointmentId = appt.Id,
            PatientId = patient.Id,
            DoctorId = doctor.Id,
            Diagnosis = "Hypertension"
        };
        db.MedicalRecords.Add(record);
        await db.SaveChangesAsync();

        var storage = new InMemoryFileStorage();
        var audit = new AuditLogService(db, new HttpContextAccessor());
        var svc = new AttachmentService(db, storage, audit, NullLogger<AttachmentService>.Instance);

        // Patient uploads lab result
        await using var patStream = new MemoryStream(Encoding.UTF8.GetBytes("CBC normal"));
        var patUpload = await svc.UploadAsync(record.Id, patStream, "lab.pdf", "application/pdf", patStream.Length, "Blood test", patientUser.Id);
        Assert.True(patUpload.Success);

        // Stranger is rejected
        await using var strangerStream = new MemoryStream(Encoding.UTF8.GetBytes("bad"));
        var strangerUpload = await svc.UploadAsync(record.Id, strangerStream, "bad.pdf", "application/pdf", strangerStream.Length, null, "stranger-99");
        Assert.False(strangerUpload.Success);

        // Audit log contains the upload
        var logs = await audit.GetPagedAsync(1, 20, entityName: "Attachment", action: "Upload");
        Assert.Single(logs.Items);

        // Download works
        var downloaded = await svc.DownloadAsync(patUpload.Data!.Id);
        Assert.NotNull(downloaded);
        Assert.Equal("lab.pdf", downloaded.Value.FileName);

        // Doctor can delete attachment
        var del = await svc.DeleteAsync(patUpload.Data.Id, doctorUser.Id);
        Assert.True(del.Success);
    }

    [Fact]
    public async Task Messaging_AllowsParticipants_AndBlocksStrangers()
    {
        await using var db = CreateDb(nameof(Messaging_AllowsParticipants_AndBlocksStrangers));
        var (patientUser, patient, doctorUser, doctor, clinic) = await SeedCoreAsync(db);

        var appt = new Appointment
        {
            PatientId = patient.Id,
            DoctorId = doctor.Id,
            ClinicId = clinic.Id,
            ScheduledStart = DateTime.UtcNow.AddDays(1),
            ScheduledEnd = DateTime.UtcNow.AddDays(1).AddMinutes(30),
            Status = AppointmentStatus.Confirmed,
            ConfirmationCode = "MSG123"
        };
        db.Appointments.Add(appt);
        await db.SaveChangesAsync();

        var svc = new MessageService(db, new NoOpRealtimeNotifier());

        var send = await svc.SendAsync(new SendMessageRequest { AppointmentId = appt.Id, Content = "Hello Doctor" }, patientUser.Id);
        Assert.True(send.Success);
        Assert.Equal(1, await svc.GetUnreadCountAsync(doctorUser.Id));

        var forbidden = await svc.GetByAppointmentAsync(appt.Id, "other-user");
        Assert.False(forbidden.Success);

        await svc.MarkAppointmentMessagesReadAsync(appt.Id, doctorUser.Id);
        Assert.Equal(0, await svc.GetUnreadCountAsync(doctorUser.Id));
    }

    [Fact]
    public async Task ReminderWorker_Sends24hAnd2hReminders_AndMarksStaleAsNoShow()
    {
        var dbName = nameof(ReminderWorker_Sends24hAnd2hReminders_AndMarksStaleAsNoShow);
        var email = new FakeEmailService();

        var services = new ServiceCollection();
        services.AddDbContext<ShefaaDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddSingleton<IEmailService>(email);
        services.AddSingleton<IRealtimeNotifier, NoOpRealtimeNotifier>();
        var sp = services.BuildServiceProvider();

        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ShefaaDbContext>();
            var (_, patient, _, doctor, clinic) = await SeedCoreAsync(db);

            db.Appointments.AddRange(
                new Appointment
                {
                    PatientId = patient.Id, DoctorId = doctor.Id, ClinicId = clinic.Id,
                    ScheduledStart = DateTime.UtcNow.AddHours(10), ScheduledEnd = DateTime.UtcNow.AddHours(10.5),
                    Status = AppointmentStatus.Confirmed, ConfirmationCode = "R24"
                },
                new Appointment
                {
                    PatientId = patient.Id, DoctorId = doctor.Id, ClinicId = clinic.Id,
                    ScheduledStart = DateTime.UtcNow.AddHours(1), ScheduledEnd = DateTime.UtcNow.AddHours(1.5),
                    Status = AppointmentStatus.Confirmed, ConfirmationCode = "R2"
                },
                new Appointment
                {
                    PatientId = patient.Id, DoctorId = doctor.Id, ClinicId = clinic.Id,
                    ScheduledStart = DateTime.UtcNow.AddHours(-5), ScheduledEnd = DateTime.UtcNow.AddHours(-4.5),
                    Status = AppointmentStatus.Confirmed, ConfirmationCode = "STALE"
                });
            await db.SaveChangesAsync();
        }

        var worker = new AppointmentReminderBackgroundService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AppointmentReminderBackgroundService>.Instance);

        await worker.RunCycleAsync();
        // Second run should be idempotent (no duplicate emails)
        await worker.RunCycleAsync();

        Assert.Equal(2, email.Sent.Count);

        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ShefaaDbContext>();
            var stale = await db.Appointments.FirstAsync(a => a.ConfirmationCode == "STALE");
            Assert.Equal(AppointmentStatus.NoShow, stale.Status);
        }
    }

    [Fact]
    public async Task FullBookingAndSchedulingLifecycle_WorksEndToEnd()
    {
        await using var db = CreateDb(nameof(FullBookingAndSchedulingLifecycle_WorksEndToEnd));
        var (patientUser, _, _, doctor, clinic) = await SeedCoreAsync(db);
        var http = new HttpContextAccessor();
        var audit = new AuditLogService(db, http);
        var apptSvc = new AppointmentService(db, http, new NoOpRealtimeNotifier(), audit);
        var docSvc = new DoctorService(db, null!, http);

        // 1. Pick tomorrow's day of week and add a 2-hour shift (4 slots of 30m)
        var tomorrow = DateTime.UtcNow.Date.AddDays(1);
        var tomorrowDow = (WeekDay)(int)tomorrow.DayOfWeek;

        var s1 = await docSvc.AddScheduleAsync(doctor.Id, new Shefaa.Application.DTOs.Schedules.CreateDoctorScheduleRequest
        {
            ClinicId = clinic.Id,
            DayOfWeek = tomorrowDow,
            StartTime = "09:00",
            EndTime = "11:00",
            SlotDurationMinutes = 30
        });
        Assert.True(s1.Success);
        Assert.Equal(clinic.Name, s1.Data!.ClinicName);

        // 2. Overlapping shift must be rejected
        var overlap = await docSvc.AddScheduleAsync(doctor.Id, new Shefaa.Application.DTOs.Schedules.CreateDoctorScheduleRequest
        {
            ClinicId = clinic.Id,
            DayOfWeek = tomorrowDow,
            StartTime = "10:00",
            EndTime = "12:00",
            SlotDurationMinutes = 30
        });
        Assert.False(overlap.Success);

        // 3. Availability calendar shows 4 open slots for tomorrow
        var cal = await docSvc.GetAvailabilityCalendarAsync(doctor.Id, clinic.Id, days: 7);
        var tomorrowCal = cal.First(c => c.Date == tomorrow.ToString("yyyy-MM-dd"));
        Assert.Equal(4, tomorrowCal.TotalSlots);
        Assert.Equal(4, tomorrowCal.AvailableSlots);

        // 4. GetAvailableSlots returns 4 sorted UTC slots
        var slots = await docSvc.GetAvailableSlotsAsync(doctor.Id, tomorrow, clinic.Id);
        Assert.Equal(4, slots.Count);
        Assert.All(slots, sl => Assert.True(sl.IsAvailable));

        // 5. Patient books the first slot (09:00)
        var booked = await apptSvc.CreateAsync(new CreateAppointmentRequest
        {
            DoctorId = doctor.Id,
            ClinicId = clinic.Id,
            ScheduledStart = slots[0].Start,
            ReasonForVisit = "Routine Checkup"
        }, patientUser.Id);
        Assert.True(booked.Success);

        // Calendar now shows 3 open slots
        var calAfterBook = await docSvc.GetAvailabilityCalendarAsync(doctor.Id, clinic.Id, days: 7);
        Assert.Equal(3, calAfterBook.First(c => c.Date == tomorrow.ToString("yyyy-MM-dd")).AvailableSlots);

        // 6. Doctor adds time-off covering the 3rd slot (10:00-10:30); rescheduling to it must fail
        db.DoctorTimeOffs.Add(new Shefaa.Domain.Schedules.DoctorTimeOff
        {
            DoctorId = doctor.Id,
            StartAt = slots[2].Start,
            EndAt = slots[2].End,
            Reason = "Meeting"
        });
        await db.SaveChangesAsync();

        var badResched = await apptSvc.RescheduleAsync(booked.Data!.Id, new RescheduleAppointmentRequest { NewStart = slots[2].Start }, patientUser.Id);
        Assert.False(badResched.Success);

        // 7. Rescheduling to the 2nd slot (09:30) succeeds and frees the 1st slot
        var goodResched = await apptSvc.RescheduleAsync(booked.Data.Id, new RescheduleAppointmentRequest { NewStart = slots[1].Start }, patientUser.Id);
        Assert.True(goodResched.Success);

        var slotsAfterResched = await docSvc.GetAvailableSlotsAsync(doctor.Id, tomorrow, clinic.Id);
        Assert.True(slotsAfterResched[0].IsAvailable);  // 09:00 freed
        Assert.False(slotsAfterResched[1].IsAvailable); // 09:30 taken
        Assert.False(slotsAfterResched[2].IsAvailable); // 10:00 time-off
        Assert.True(slotsAfterResched[3].IsAvailable);  // 10:30 open

        // 8. Cancelling frees the 2nd slot and logs audit trail
        var cancelled = await apptSvc.CancelAsync(booked.Data.Id, "Cannot make it", patientUser.Id);
        Assert.True(cancelled.Success);

        var slotsAfterCancel = await docSvc.GetAvailableSlotsAsync(doctor.Id, tomorrow, clinic.Id);
        Assert.True(slotsAfterCancel[1].IsAvailable);

        var auditLogs = await audit.GetPagedAsync(1, 50, entityName: "Appointment");
        Assert.Contains(auditLogs.Items, x => x.Action == "Create");
        Assert.Contains(auditLogs.Items, x => x.Action == "Reschedule");
        Assert.Contains(auditLogs.Items, x => x.Action == "Cancel");
    }
}
