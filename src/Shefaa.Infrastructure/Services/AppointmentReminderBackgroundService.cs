using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shefaa.Application.DTOs.Notifications;
using Shefaa.Application.Interfaces;
using Shefaa.Domain.Enums;
using Shefaa.Domain.Notifications;
using Shefaa.Infrastructure.Persistence;

namespace Shefaa.Infrastructure.Services;

/// <summary>
/// Periodic background worker that:
/// 1) Sends 24-hour and 2-hour appointment reminders (in-app + SignalR + Email).
/// 2) Automatically marks missed appointments as NoShow after a 2-hour grace period.
/// </summary>
public class AppointmentReminderBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AppointmentReminderBackgroundService> _logger;
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    public AppointmentReminderBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<AppointmentReminderBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Delay briefly on startup so migrations/seeding complete first
        try { await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunCycleAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error in AppointmentReminderBackgroundService cycle.");
            }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task RunCycleAsync(CancellationToken ct = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShefaaDbContext>();
        var email = scope.ServiceProvider.GetRequiredService<IEmailService>();
        var realtime = scope.ServiceProvider.GetRequiredService<IRealtimeNotifier>();

        var now = DateTime.UtcNow;

        // 1. 24-hour reminders (between 2h and 24h from now)
        var upcoming24h = await db.Appointments
            .Include(a => a.Patient).ThenInclude(p => p!.User)
            .Include(a => a.Doctor).ThenInclude(d => d!.User)
            .Include(a => a.Clinic)
            .Where(a => !a.Reminder24hSent
                        && (a.Status == AppointmentStatus.Confirmed || a.Status == AppointmentStatus.Pending)
                        && a.ScheduledStart > now.AddHours(2)
                        && a.ScheduledStart <= now.AddHours(24))
            .Take(100)
            .ToListAsync(ct);

        foreach (var appt in upcoming24h)
        {
            await SendReminderAsync(db, email, realtime, appt, 24, ct);
            appt.Reminder24hSent = true;
        }

        // 2. 2-hour reminders (between now and 2h from now)
        var upcoming2h = await db.Appointments
            .Include(a => a.Patient).ThenInclude(p => p!.User)
            .Include(a => a.Doctor).ThenInclude(d => d!.User)
            .Include(a => a.Clinic)
            .Where(a => !a.Reminder2hSent
                        && (a.Status == AppointmentStatus.Confirmed || a.Status == AppointmentStatus.Pending)
                        && a.ScheduledStart > now
                        && a.ScheduledStart <= now.AddHours(2))
            .Take(100)
            .ToListAsync(ct);

        foreach (var appt in upcoming2h)
        {
            await SendReminderAsync(db, email, realtime, appt, 2, ct);
            appt.Reminder2hSent = true;
        }

        // 3. Auto-mark stale appointments as NoShow (2 hours past scheduled end)
        var staleThreshold = now.AddHours(-2);
        var stale = await db.Appointments
            .Where(a => (a.Status == AppointmentStatus.Pending || a.Status == AppointmentStatus.Confirmed)
                        && a.ScheduledEnd < staleThreshold)
            .Take(100)
            .ToListAsync(ct);

        foreach (var appt in stale)
        {
            var prev = appt.Status;
            appt.Status = AppointmentStatus.NoShow;
            appt.UpdatedAt = now;
            db.AppointmentStatusHistories.Add(new Domain.Appointments.AppointmentStatusHistory
            {
                AppointmentId = appt.Id,
                FromStatus = prev,
                ToStatus = AppointmentStatus.NoShow,
                ChangedBy = "system:reminder-worker",
                Notes = "Automatically marked NoShow after grace period."
            });
        }

        if (upcoming24h.Count > 0 || upcoming2h.Count > 0 || stale.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            _logger.LogInformation(
                "Reminder cycle processed: {R24} 24h reminders, {R2} 2h reminders, {Stale} auto NoShow.",
                upcoming24h.Count, upcoming2h.Count, stale.Count);
        }
    }

    private static async Task SendReminderAsync(
        ShefaaDbContext db,
        IEmailService email,
        IRealtimeNotifier realtime,
        Domain.Appointments.Appointment appt,
        int hoursBefore,
        CancellationToken ct)
    {
        if (appt.Patient?.User == null || appt.Doctor?.User == null) return;

        var patientName = $"{appt.Patient.User.FirstName} {appt.Patient.User.LastName}".Trim();
        var doctorName = $"{appt.Doctor.User.FirstName} {appt.Doctor.User.LastName}".Trim();
        var clinicName = appt.Clinic?.Name ?? "Shefaa Clinic";

        var notif = new Notification
        {
            UserId = appt.Patient.UserId,
            Type = NotificationType.AppointmentReminder,
            Title = $"Appointment reminder ({hoursBefore}h)",
            Message = $"Reminder: You have an appointment with Dr. {doctorName} at {clinicName} on {appt.ScheduledStart:yyyy-MM-dd HH:mm}.",
            AppointmentId = appt.Id,
            SentAt = DateTime.UtcNow
        };
        db.Notifications.Add(notif);

        if (!string.IsNullOrWhiteSpace(appt.Patient.User.Email))
        {
            await email.SendAppointmentReminderAsync(
                appt.Patient.User.Email, patientName, doctorName, appt.ScheduledStart, clinicName, hoursBefore, ct);
        }

        await realtime.NotifyUserAsync(appt.Patient.UserId, new NotificationDto
        {
            Id = notif.Id,
            Type = notif.Type,
            Title = notif.Title,
            Message = notif.Message,
            AppointmentId = notif.AppointmentId,
            IsRead = false,
            SentAt = notif.SentAt,
            CreatedAt = notif.CreatedAt
        }, ct);
    }
}
