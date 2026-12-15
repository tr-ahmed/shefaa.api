using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Shefaa.Application.Interfaces;
using Shefaa.Domain.Clinics;
using Shefaa.Domain.Doctors;
using Shefaa.Domain.Enums;
using Shefaa.Domain.Identity;
using Shefaa.Domain.Patients;
using Shefaa.Domain.Schedules;
using Shefaa.Infrastructure.Identity;
using Shefaa.Infrastructure.Persistence;
using Shefaa.Infrastructure.Services;

namespace Shefaa.Api.Extensions;

public static class ApplicationServiceExtensions
{
    public static IServiceCollection AddShefaaApplicationServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Settings
        var jwtSettings = JwtSettingsBinder.Bind(configuration);
        services.AddSingleton(jwtSettings);

        var smtpSettings = new SmtpSettings();
        configuration.GetSection("Smtp").Bind(smtpSettings);
        services.Configure<SmtpSettings>(configuration.GetSection("Smtp"));

        var storageSettings = new StorageSettings();
        configuration.GetSection("Storage").Bind(storageSettings);
        services.Configure<StorageSettings>(configuration.GetSection("Storage"));

        if (storageSettings.Provider.Equals("S3", StringComparison.OrdinalIgnoreCase))
        {
            services.AddHttpClient<IFileStorageService, S3FileStorageService>();
        }
        else
        {
            services.AddSingleton<IFileStorageService, LocalFileStorageService>();
        }

        // Token service
        services.AddHttpContextAccessor();
        services.AddScoped<IJwtTokenService, JwtTokenService>();

        // Application services
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<ISpecialtyService, SpecialtyService>();
        services.AddScoped<IClinicService, ClinicService>();
        services.AddScoped<IDoctorService, DoctorService>();
        services.AddScoped<IPatientService, PatientService>();
        services.AddScoped<IAppointmentService, AppointmentService>();
        services.AddScoped<IMedicalRecordService, MedicalRecordService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IReviewService, ReviewService>();
        services.AddScoped<IAttachmentService, AttachmentService>();
        services.AddScoped<IReportingService, ReportingService>();
        services.AddScoped<IEmailService, EmailService>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<IMessageService, MessageService>();

        // Background workers
        services.AddHostedService<AppointmentReminderBackgroundService>();

        return services;
    }

    /// <summary>
    /// Seeds default roles (already configured in EF), default system admin, and a few sample specialties.
    /// </summary>
    public static async Task SeedAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Seeder");

        try
        {
            var db = services.GetRequiredService<ShefaaDbContext>();
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = services.GetRequiredService<RoleManager<ApplicationRole>>();

            // Ensure database exists (for first-run convenience). Migrations are still the recommended path.
            var dbProvider = Environment.GetEnvironmentVariable("DB_PROVIDER") ?? "SqlServer";
            if (dbProvider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
            {
                await db.Database.EnsureCreatedAsync();
            }
            else
            {
                await db.Database.MigrateAsync();

                // Repair any historical schema drift on Appointments payment columns (idempotent)
                await db.Database.ExecuteSqlRawAsync(@"
                    IF COL_LENGTH('Appointments', 'PaymentMethod') IS NULL
                        ALTER TABLE [Appointments] ADD [PaymentMethod] int NULL;
                    IF COL_LENGTH('Appointments', 'PaymentDate') IS NULL
                        ALTER TABLE [Appointments] ADD [PaymentDate] datetime2 NULL;
                    IF COL_LENGTH('Appointments', 'PaymentReference') IS NULL
                        ALTER TABLE [Appointments] ADD [PaymentReference] nvarchar(200) NULL;
                ");
            }

            // Roles are seeded via EF Core configuration; ensure they exist (idempotent).
            string[] roles = { "Patient", "Doctor", "ClinicStaff", "ClinicAdmin", "SystemAdmin" };
            foreach (var role in roles)
            {
                if (!await roleManager.RoleExistsAsync(role))
                {
                    var userType = Enum.TryParse<UserType>(role, out var t) ? t : UserType.Patient;
                    await roleManager.CreateAsync(new ApplicationRole(role, userType));
                }
            }

            // Default admin — ensure exists AND has SystemAdmin role
            const string adminEmail = "admin@shefaa.local";
            var existingAdmin = await userManager.FindByEmailAsync(adminEmail);
            if (existingAdmin == null)
            {
                var admin = new ApplicationUser
                {
                    UserName = adminEmail,
                    Email = adminEmail,
                    FirstName = "System",
                    LastName = "Admin",
                    UserType = UserType.SystemAdmin,
                    EmailConfirmed = true,
                    IsActive = true
                };
                var result = await userManager.CreateAsync(admin, "Admin@1234");
                if (result.Succeeded)
                {
                    await userManager.AddToRoleAsync(admin, "SystemAdmin");
                    logger.LogInformation("Seeded default admin user: {Email}", adminEmail);
                }
                else
                {
                    logger.LogWarning("Failed to seed admin: {Errors}", string.Join(", ", result.Errors.Select(e => e.Description)));
                }
            }
            else
            {
                if (existingAdmin.UserType != UserType.SystemAdmin || !existingAdmin.IsActive)
                {
                    existingAdmin.UserType = UserType.SystemAdmin;
                    existingAdmin.IsActive = true;
                    await userManager.UpdateAsync(existingAdmin);
                }
                if (!await userManager.IsInRoleAsync(existingAdmin, "SystemAdmin"))
                {
                    await userManager.AddToRoleAsync(existingAdmin, "SystemAdmin");
                    logger.LogInformation("Restored SystemAdmin role for {Email}", adminEmail);
                }
            }

            // Dedicated backup SystemAdmin account
            const string superAdminEmail = "superadmin@shefaa.local";
            if (await userManager.FindByEmailAsync(superAdminEmail) == null)
            {
                var superAdmin = new ApplicationUser
                {
                    UserName = superAdminEmail,
                    Email = superAdminEmail,
                    FirstName = "Super",
                    LastName = "Admin",
                    UserType = UserType.SystemAdmin,
                    EmailConfirmed = true,
                    IsActive = true
                };
                var res = await userManager.CreateAsync(superAdmin, "Admin@1234");
                if (res.Succeeded)
                {
                    await userManager.AddToRoleAsync(superAdmin, "SystemAdmin");
                    logger.LogInformation("Seeded backup admin user: {Email}", superAdminEmail);
                }
            }

            // Idempotent demo data seed (runs safely on startup; skips existing records)
            await app.SeedDemoAsync();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error during database seeding. App will continue without seeding.");
        }
    }
}