using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Shefaa.Domain.Appointments;
using Shefaa.Domain.Clinics;
using Shefaa.Domain.Doctors;
using Shefaa.Domain.Enums;
using Shefaa.Domain.Identity;
using Shefaa.Domain.MedicalRecords;
using Shefaa.Domain.Notifications;
using Shefaa.Domain.Patients;
using Shefaa.Domain.Reviews;
using Shefaa.Domain.Schedules;
using Shefaa.Domain.Specialties;
using Shefaa.Infrastructure.Persistence;

namespace Shefaa.Api.Extensions;

/// <summary>
/// Idempotent demo data seeder for realistic end-to-end testing across all roles and screens.
/// Safe to execute multiple times: checks for existing records before inserting.
/// </summary>
public static class DemoDataSeeder
{
    public const string DemoPassword = "Demo@1234";

    public static async Task SeedDemoAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("DemoDataSeeder");
        var db = services.GetRequiredService<ShefaaDbContext>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

        logger.LogInformation("Starting DemoDataSeeder...");

        // ── 1. Specialties ───────────────────────────────────────────────────
        var specialtySpecs = new (string Name, string NameAr, string Desc)[]
        {
            ("Cardiology",        "القلب والأوعية الدموية", "Diagnosis and treatment of heart and vascular diseases."),
            ("Dermatology",       "الجلدية والتجميل",       "Skin, hair, nail care and cosmetic dermatology."),
            ("Pediatrics",        "طب الأطفال",             "Comprehensive healthcare for infants, children, and adolescents."),
            ("Orthopedics",       "جراحة العظام",           "Bones, joints, ligaments, tendons, and sports injuries."),
            ("Internal Medicine", "الباطنة العامة",         "Adult primary care, diabetes, hypertension, and chronic care."),
            ("Ophthalmology",     "طب وجراحة العيون",       "Vision care, eye exams, and ophthalmic procedures."),
            ("Dentistry",         "طب وجراحة الأسنان",      "Dental care, orthodontics, implants, and oral surgery."),
            ("Neurology",         "المخ والأعصاب",          "Disorders of the brain, spine, and nervous system.")
        };

        var specialties = new Dictionary<string, Specialty>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in specialtySpecs)
        {
            var existing = await db.Specialties.FirstOrDefaultAsync(x => x.Name == s.Name);
            if (existing == null)
            {
                existing = new Specialty
                {
                    Name = s.Name,
                    NameAr = s.NameAr,
                    Description = s.Desc,
                    IsActive = true
                };
                db.Specialties.Add(existing);
                await db.SaveChangesAsync();
            }
            specialties[s.Name] = existing;
        }
        logger.LogInformation("Specialties ready: {Count}", specialties.Count);

        // ── 2. Helper to create/get Identity user ────────────────────────────
        async Task<ApplicationUser> EnsureUserAsync(
            string email, string firstName, string lastName, string role, UserType userType,
            Gender gender, string phone, string city, DateTime? dob = null, bool isActive = true)
        {
            var user = await userManager.FindByEmailAsync(email);
            if (user == null)
            {
                user = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                    FirstName = firstName,
                    LastName = lastName,
                    UserType = userType,
                    Gender = gender,
                    PhoneNumber = phone,
                    City = city,
                    Country = "Egypt",
                    DateOfBirth = dob,
                    EmailConfirmed = true,
                    IsActive = isActive
                };
                var res = await userManager.CreateAsync(user, DemoPassword);
                if (!res.Succeeded)
                {
                    throw new InvalidOperationException($"Failed creating user {email}: {string.Join(", ", res.Errors.Select(e => e.Description))}");
                }
                await userManager.AddToRoleAsync(user, role);
            }
            return user;
        }

        // ── 3. Clinic Admins (2 Active + 1 Pending Approval) ─────────────────
        var clinicAdmin1 = await EnsureUserAsync("clinic1@shefaa.local", "Tarek", "El-Sayed", "ClinicAdmin", UserType.ClinicAdmin, Gender.Male, "01001112233", "Cairo");
        var clinicAdmin2 = await EnsureUserAsync("clinic2@shefaa.local", "Nadia", "Hassan", "ClinicAdmin", UserType.ClinicAdmin, Gender.Female, "01002223344", "Alexandria");
        await EnsureUserAsync("pending.clinic@shefaa.local", "Karim", "Mostafa", "ClinicAdmin", UserType.ClinicAdmin, Gender.Male, "01003334455", "Giza", isActive: false);

        // ── 4. Clinics ───────────────────────────────────────────────────────
        var clinicSpecs = new (string Name, string NameAr, string Spec, string City, string Gov, string Address, string Phone, string Email, double Lat, double Lng, string OwnerId)[]
        {
            ("Al-Noor Specialized Clinic", "عيادة النور التخصصية", "Cardiology", "Nasr City", "Cairo",
             "45 Abbas El-Akkad St, Nasr City, Cairo", "0222745100", "alnoor@shefaa.local", 30.0561, 31.3301, clinicAdmin1.Id),
            ("Al-Shifa Medical Center", "مركز الشفاء الطبي", "Internal Medicine", "Dokki", "Giza",
             "18 Tahrir St, Dokki, Giza", "0237601200", "alshifa@shefaa.local", 30.0385, 31.2122, clinicAdmin1.Id),
            ("Maadi Care Polyclinic", "مجمع عيادات المعادي كير", "Pediatrics", "Maadi", "Cairo",
             "12 Road 9, Maadi, Cairo", "0223584400", "maadicare@shefaa.local", 29.9602, 31.2569, clinicAdmin2.Id),
            ("Smouha Modern Clinic", "عيادات سموحة الحديثة", "Dentistry", "Smouha", "Alexandria",
             "24 Fawzy Moaz St, Smouha, Alexandria", "034258900", "smouha@shefaa.local", 31.2156, 29.9420, clinicAdmin2.Id)
        };

        var clinics = new List<Clinic>();
        foreach (var c in clinicSpecs)
        {
            var existing = await db.Clinics.FirstOrDefaultAsync(x => x.Email == c.Email);
            if (existing == null)
            {
                existing = new Clinic
                {
                    Name = c.Name,
                    NameAr = c.NameAr,
                    Description = $"{c.Name} — {c.NameAr}",
                    City = c.City,
                    Governorate = c.Gov,
                    Address = c.Address,
                    PhoneNumber = c.Phone,
                    Email = c.Email,
                    Latitude = c.Lat,
                    Longitude = c.Lng,
                    OpeningTime = new TimeSpan(9, 0, 0),
                    ClosingTime = new TimeSpan(22, 0, 0),
                    SpecialtyId = specialties[c.Spec].Id,
                    OwnerUserId = c.OwnerId,
                    IsActive = true
                };
                db.Clinics.Add(existing);
                await db.SaveChangesAsync();
            }
            clinics.Add(existing);
        }
        logger.LogInformation("Clinics ready: {Count}", clinics.Count);

        // ── 5. Clinic Staff ──────────────────────────────────────────────────
        var staffSpecs = new (string Email, string First, string Last, Gender Gender, string Phone, string Position, StaffRole Role, int ClinicIdx)[]
        {
            ("staff1@shefaa.local", "Salma", "Adel", Gender.Female, "01112223344", "Front Desk Receptionist", StaffRole.Receptionist, 0),
            ("staff2@shefaa.local", "Mina", "George", Gender.Male, "01113334455", "Senior Nurse", StaffRole.Nurse, 1)
        };
        foreach (var st in staffSpecs)
        {
            var u = await EnsureUserAsync(st.Email, st.First, st.Last, "ClinicStaff", UserType.ClinicStaff, st.Gender, st.Phone, "Cairo");
            if (!await db.ClinicStaff.AnyAsync(x => x.UserId == u.Id))
            {
                db.ClinicStaff.Add(new ClinicStaff
                {
                    UserId = u.Id,
                    ClinicId = clinics[st.ClinicIdx].Id,
                    Position = st.Position,
                    Role = st.Role,
                    IsActive = true
                });
                await db.SaveChangesAsync();
            }
        }

        // ── 6. Doctors + Clinic Memberships + Weekly Schedules ───────────────
        var doctorSpecs = new (string Email, string First, string Last, Gender Gender, string Phone, string Spec, string License, int Exp, decimal Fee, decimal Rating, int Reviews, string Bio, string Edu, int[] ClinicIndices)[]
        {
            ("doctor1@shefaa.local", "Ahmed", "Mansour", Gender.Male, "01015550001", "Cardiology", "EG-CARD-1001", 14, 450m, 4.9m, 2,
             "استشاري أمراض القلب والأوعية الدموية والقسطرة التشخيصية. Consultant Cardiologist specializing in hypertension and preventive cardiology.",
             "MD Cardiology, Cairo University (Kasr Al-Ainy)", new[] { 0, 1 }),
            ("doctor2@shefaa.local", "Mona", "El-Sharif", Gender.Female, "01015550002", "Dermatology", "EG-DERM-1002", 10, 350m, 4.8m, 1,
             "أخصائية الأمراض الجلدية والتجميل والليزر. Specialist in clinical dermatology and laser treatments.",
             "MSc Dermatology, Ain Shams University", new[] { 0, 2 }),
            ("doctor3@shefaa.local", "Khaled", "Nabil", Gender.Male, "01015550003", "Pediatrics", "EG-PED-1003", 12, 300m, 4.7m, 1,
             "استشاري طب الأطفال وحديثي الولادة وحساسية الصدر. Consultant Pediatrician & Neonatologist.",
             "MD Pediatrics, Cairo University", new[] { 2 }),
            ("doctor4@shefaa.local", "Sherif", "Gamal", Gender.Male, "01015550004", "Orthopedics", "EG-ORTH-1004", 16, 500m, 4.9m, 0,
             "أستاذ مساعد جراحة العظام والمفاصل وإصابات الملاعب. Orthopedic & Sports Injury Surgeon.",
             "MD Orthopedics, Ain Shams University", new[] { 1 }),
            ("doctor5@shefaa.local", "Heba", "Youssef", Gender.Female, "01015550005", "Internal Medicine", "EG-INT-1005", 9, 320m, 4.6m, 0,
             "أخصائية الباطنة العامة والسكري والغدد الصماء. Internal Medicine & Diabetes Specialist.",
             "MSc Internal Medicine, Alexandria University", new[] { 1, 3 }),
            ("doctor6@shefaa.local", "Omar", "Fathy", Gender.Male, "01015550006", "Dentistry", "EG-DENT-1006", 8, 280m, 4.8m, 0,
             "أخصائي طب وجراحة الفم وزراعة وتجميل الأسنان. Dental Implants & Cosmetic Dentistry Specialist.",
             "BDS & MSc Oral Surgery, Alexandria University", new[] { 3 })
        };

        var doctors = new List<Doctor>();
        var workDays = new[] { WeekDay.Saturday, WeekDay.Sunday, WeekDay.Monday, WeekDay.Tuesday, WeekDay.Wednesday, WeekDay.Thursday };

        foreach (var d in doctorSpecs)
        {
            var u = await EnsureUserAsync(d.Email, d.First, d.Last, "Doctor", UserType.Doctor, d.Gender, d.Phone, "Cairo");
            var doc = await db.Doctors.FirstOrDefaultAsync(x => x.UserId == u.Id);
            if (doc == null)
            {
                doc = new Doctor
                {
                    UserId = u.Id,
                    SpecialtyId = specialties[d.Spec].Id,
                    LicenseNumber = d.License,
                    YearsOfExperience = d.Exp,
                    Biography = d.Bio,
                    Education = d.Edu,
                    DefaultConsultationFee = d.Fee,
                    DefaultAppointmentDurationMinutes = 30,
                    Rating = d.Rating,
                    TotalReviews = d.Reviews,
                    IsAvailableForBooking = true,
                    IsActive = true
                };
                db.Doctors.Add(doc);
                await db.SaveChangesAsync();
            }
            doctors.Add(doc);

            // Link doctor to clinics & add weekly schedules
            for (int i = 0; i < d.ClinicIndices.Length; i++)
            {
                var clinic = clinics[d.ClinicIndices[i]];
                if (!await db.ClinicDoctors.AnyAsync(cd => cd.ClinicId == clinic.Id && cd.DoctorId == doc.Id))
                {
                    db.ClinicDoctors.Add(new ClinicDoctor
                    {
                        ClinicId = clinic.Id,
                        DoctorId = doc.Id,
                        ConsultationFee = d.Fee,
                        IsPrimary = i == 0
                    });
                    await db.SaveChangesAsync();
                }

                // Morning & evening shifts on Sat..Thu
                if (!await db.DoctorSchedules.AnyAsync(s => s.DoctorId == doc.Id && s.ClinicId == clinic.Id))
                {
                    foreach (var day in workDays)
                    {
                        db.DoctorSchedules.Add(new DoctorSchedule
                        {
                            DoctorId = doc.Id,
                            ClinicId = clinic.Id,
                            DayOfWeek = day,
                            StartTime = new TimeSpan(10, 0, 0),
                            EndTime = new TimeSpan(14, 0, 0),
                            SlotDurationMinutes = 30,
                            IsActive = true
                        });
                        db.DoctorSchedules.Add(new DoctorSchedule
                        {
                            DoctorId = doc.Id,
                            ClinicId = clinic.Id,
                            DayOfWeek = day,
                            StartTime = new TimeSpan(17, 0, 0),
                            EndTime = new TimeSpan(21, 0, 0),
                            SlotDurationMinutes = 30,
                            IsActive = true
                        });
                    }
                    await db.SaveChangesAsync();
                }
            }
        }
        logger.LogInformation("Doctors & schedules ready: {Count}", doctors.Count);

        // ── 7. Patients ──────────────────────────────────────────────────────
        var patientSpecs = new (string Email, string First, string Last, Gender Gender, string Phone, string City, DateTime Dob, BloodType Blood, string Mrn, string? Allergies, string? Chronic)[]
        {
            ("patient1@shefaa.local", "Mohamed", "Ibrahim", Gender.Male, "01221110001", "Cairo", new DateTime(1990, 4, 15), BloodType.OPositive, "MRN-2026-001", "Penicillin", "Mild Hypertension"),
            ("patient2@shefaa.local", "Sara", "Mahmoud", Gender.Female, "01221110002", "Giza", new DateTime(1995, 8, 22), BloodType.APositive, "MRN-2026-002", null, null),
            ("patient3@shefaa.local", "Youssef", "Tarek", Gender.Male, "01221110003", "Cairo", new DateTime(1985, 1, 10), BloodType.BPositive, "MRN-2026-003", "Aspirin", "Type 2 Diabetes"),
            ("patient4@shefaa.local", "Nourhan", "Samir", Gender.Female, "01221110004", "Alexandria", new DateTime(1998, 11, 5), BloodType.ABPositive, "MRN-2026-004", null, "Seasonal Asthma"),
            ("patient5@shefaa.local", "Hassan", "Ali", Gender.Male, "01221110005", "Cairo", new DateTime(1978, 6, 30), BloodType.ONegative, "MRN-2026-005", "Sulfa Drugs", "Hypertension")
        };

        var patients = new List<Patient>();
        foreach (var p in patientSpecs)
        {
            var u = await EnsureUserAsync(p.Email, p.First, p.Last, "Patient", UserType.Patient, p.Gender, p.Phone, p.City, p.Dob);
            var pat = await db.Patients.FirstOrDefaultAsync(x => x.UserId == u.Id);
            if (pat == null)
            {
                pat = new Patient
                {
                    UserId = u.Id,
                    MedicalRecordNumber = p.Mrn,
                    BloodType = p.Blood,
                    Allergies = p.Allergies,
                    ChronicDiseases = p.Chronic,
                    EmergencyContactName = "Family Contact",
                    EmergencyContactPhone = "01009998877",
                    InsuranceProvider = "Bupa Egypt",
                    InsurancePolicyNumber = $"POL-{p.Mrn}"
                };
                db.Patients.Add(pat);
                await db.SaveChangesAsync();
            }
            patients.Add(pat);
        }
        logger.LogInformation("Patients ready: {Count}", patients.Count);

        // ── 8. Appointments (Past Completed, Today Queue/Confirmed, Future Pending, Cancelled) ──
        var today = DateTime.UtcNow.Date;
        var apptSpecs = new (string Code, int PatIdx, int DocIdx, int ClinicIdx, int DayOffset, int Hour, int Min, AppointmentStatus Status, string Reason, PaymentMethod PayMethod, bool IsPaid, int? QueueNum)[]
        {
            // Completed (past)
            ("SHF-DEMO-01", 0, 0, 0, -10, 10,  0, AppointmentStatus.Completed, "متابعة ضغط الدم وآلام الصدر الخفيفة", PaymentMethod.Card, true, null),
            ("SHF-DEMO-02", 1, 1, 0,  -7, 11, 30, AppointmentStatus.Completed, "حساسية جلدية وجفاف بالبشرة", PaymentMethod.Cash, true, null),
            ("SHF-DEMO-03", 2, 0, 1,  -5, 18,  0, AppointmentStatus.Completed, "فحص دوري للقلب ورسم قلب", PaymentMethod.InstaPay, true, null),
            ("SHF-DEMO-04", 3, 2, 2,  -3, 12,  0, AppointmentStatus.Completed, "كشف أطفال — ارتفاع درجة الحرارة وكحة", PaymentMethod.VodafoneCash, true, null),
            // Today (for Live Queue & Doctor Dashboard)
            ("SHF-DEMO-05", 0, 0, 0,   0, 10, 30, AppointmentStatus.CheckedIn, "متابعة نتائج التحاليل", PaymentMethod.Cash, true, 1),
            ("SHF-DEMO-06", 4, 0, 0,   0, 11,  0, AppointmentStatus.CheckedIn, "قياس ضغط الدم وضبط الجرعة", PaymentMethod.Card, true, 2),
            ("SHF-DEMO-07", 1, 0, 0,   0, 17, 30, AppointmentStatus.Confirmed, "كشف باطنة وقلب", PaymentMethod.InstaPay, true, 3),
            ("SHF-DEMO-08", 2, 3, 1,   0, 18,  0, AppointmentStatus.Confirmed, "ألم في الركبة اليمنى بعد التمرين", PaymentMethod.Cash, false, 1),
            // Tomorrow & Upcoming
            ("SHF-DEMO-09", 0, 1, 0,   1, 11,  0, AppointmentStatus.Confirmed, "استشارة جلدية وتجميل", PaymentMethod.VodafoneCash, true, null),
            ("SHF-DEMO-10", 3, 5, 3,   1, 18, 30, AppointmentStatus.Pending,   "تنظيف جير وفحص أسنان", PaymentMethod.Cash, false, null),
            ("SHF-DEMO-11", 4, 4, 1,   2, 10,  0, AppointmentStatus.Pending,   "متابعة السكر التراكمي", PaymentMethod.Cash, false, null),
            ("SHF-DEMO-12", 1, 2, 2,   3, 12, 30, AppointmentStatus.Confirmed, "تطعيم ومتابعة نمو الطفل", PaymentMethod.Card, true, null),
            // Cancelled
            ("SHF-DEMO-13", 2, 4, 3,  -2, 19,  0, AppointmentStatus.Cancelled, "فحص عام", PaymentMethod.Cash, false, null),
            ("SHF-DEMO-14", 4, 3, 1,   4, 17,  0, AppointmentStatus.Pending,   "آلام أسفل الظهر", PaymentMethod.Cash, false, null)
        };

        var appointments = new Dictionary<string, Appointment>();
        foreach (var a in apptSpecs)
        {
            var existing = await db.Appointments.FirstOrDefaultAsync(x => x.ConfirmationCode == a.Code);
            if (existing == null)
            {
                var start = today.AddDays(a.DayOffset).AddHours(a.Hour).AddMinutes(a.Min);
                existing = new Appointment
                {
                    ConfirmationCode = a.Code,
                    PatientId = patients[a.PatIdx].Id,
                    DoctorId = doctors[a.DocIdx].Id,
                    ClinicId = clinics[a.ClinicIdx].Id,
                    ScheduledStart = start,
                    ScheduledEnd = start.AddMinutes(30),
                    Status = a.Status,
                    ReasonForVisit = a.Reason,
                    ConsultationFee = doctors[a.DocIdx].DefaultConsultationFee,
                    PaymentMethod = a.PayMethod,
                    IsPaid = a.IsPaid,
                    PaymentDate = a.IsPaid ? start.AddHours(-2) : null,
                    QueueNumber = a.QueueNum,
                    CheckedInAt = a.Status == AppointmentStatus.CheckedIn ? DateTime.UtcNow.AddMinutes(-20) : null,
                    CancellationReason = a.Status == AppointmentStatus.Cancelled ? "ظرف طارئ للمريض" : null,
                    CancelledAt = a.Status == AppointmentStatus.Cancelled ? start.AddHours(-5) : null
                };
                db.Appointments.Add(existing);
                await db.SaveChangesAsync();
            }
            appointments[a.Code] = existing;
        }
        logger.LogInformation("Appointments ready: {Count}", appointments.Count);

        // ── 9. Medical Records & Prescriptions (for Completed Appointments) ──
        var recordSpecs = new (string Code, string Complaint, string Diagnosis, string Symptoms, string Plan, string Investigations, bool FollowUp, (string Med, string Dose, string Freq, string Dur, string Instr)[] Rx)[]
        {
            ("SHF-DEMO-01",
             "صداع متكرر وإجهاد مع ارتفاع بسيط في ضغط الدم",
             "ارتفاع ضغط الدم من الدرجة الأولى (Stage 1 Hypertension)",
             "صداع صباحي، دوخة خفيفة",
             "تقليل الملح، ممارسة المشي 30 دقيقة يومياً، الالتزام بالعلاج والمتابعة بعد أسبوعين",
             "ECG + Lipid Profile + Kidney Function",
             true,
             new[] {
                 ("Concor 5mg", "5 mg", "قرص صباحاً يومياً", "30 يوم", "بعد الإفطار"),
                 ("Aspocid 75mg", "75 mg", "قرص مساءً يومياً", "30 يوم", "بعد العشاء")
             }),
            ("SHF-DEMO-02",
             "احمرار وحكة وجفاف شديد في اليدين",
             "التهاب جلدي تحسسي (Contact Dermatitis)",
             "حكة، قشور خفيفة، احمرار",
             "تجنب المنظفات القاسية واستخدام مرطب طبي بانتظام",
             "لا توجد تحاليل مطلوبة حالياً",
             false,
             new[] {
                 ("Betaderm Cream", "طبقة رقيقة", "1×2 يومياً", "7 أيام", "موضعي على المنطقة المصابة"),
                 ("Telfast 180mg", "180 mg", "قرص مساءً", "10 أيام", "قبل النوم"),
                 ("Panthenol Cream", "كمية مناسبة", "1×3 يومياً", "14 يوم", "للترطيب المستمر")
             }),
            ("SHF-DEMO-03",
             "فحص دوري للقلب ومتابعة السكر",
             "حالة القلب مستقرة — رسم القلب طبيعي",
             "لا توجد أعراض حادة",
             "الاستمرار على نفس الجرعة مع فحص دوري كل 3 أشهر",
             "HbA1c + Echocardiogram",
             true,
             new[] {
                 ("Ator 20mg", "20 mg", "قرص مساءً", "30 يوم", "بعد العشاء"),
                 ("Glucophage 1000mg", "1000 mg", "1×2 يومياً", "30 يوم", "مع الأكل")
             }),
            ("SHF-DEMO-04",
             "ارتفاع درجة الحرارة 38.5 وكحة جافة منذ يومين",
             "التهاب بسيط في الجهاز التنفسي العلوي (Upper Respiratory Tract Infection)",
             "حرارة، كحة، احتقان بالحلق",
             "سوائل دافئة، راحة تامة، خافض حرارة عند اللزوم",
             "CBC في حال استمرار الحرارة أكثر من 3 أيام",
             false,
             new[] {
                 ("Cetal Syrup", "5 ml", "كل 6 ساعات عند اللزوم", "5 أيام", "عند ارتفاع الحرارة"),
                 ("Ivypront Syrup", "5 ml", "1×3 بعد الأكل", "7 أيام", "مهدئ للكحة")
             })
        };

        foreach (var r in recordSpecs)
        {
            var appt = appointments[r.Code];
            if (!await db.MedicalRecords.AnyAsync(x => x.AppointmentId == appt.Id))
            {
                var rec = new MedicalRecord
                {
                    AppointmentId = appt.Id,
                    PatientId = appt.PatientId,
                    DoctorId = appt.DoctorId,
                    ChiefComplaint = r.Complaint,
                    Diagnosis = r.Diagnosis,
                    Symptoms = r.Symptoms,
                    TreatmentPlan = r.Plan,
                    Investigations = r.Investigations,
                    RecordDate = appt.ScheduledStart,
                    FollowUpRequired = r.FollowUp,
                    FollowUpDate = r.FollowUp ? today.AddDays(14) : null
                };
                foreach (var rx in r.Rx)
                {
                    rec.Prescriptions.Add(new Prescription
                    {
                        MedicationName = rx.Med,
                        Dosage = rx.Dose,
                        Frequency = rx.Freq,
                        Duration = rx.Dur,
                        Instructions = rx.Instr,
                        RefillAllowed = true
                    });
                }
                db.MedicalRecords.Add(rec);
                await db.SaveChangesAsync();
            }
        }

        // ── 10. Doctor Reviews (for Completed Appointments) ──────────────────
        var reviewSpecs = new (string Code, int Rating, string Comment)[]
        {
            ("SHF-DEMO-01", 5, "دكتور ممتاز جدًا، شرح الحالة بالتفصيل والعيادة منظمة والانتظار قليل."),
            ("SHF-DEMO-02", 5, "دكتورة منى ذوق جدًا والعلاج جاب نتيجة من أول أسبوع."),
            ("SHF-DEMO-03", 5, "متابعة دقيقة جدًا واهتمام رائع بالمريض، أنصح بيه جدًا."),
            ("SHF-DEMO-04", 4, "دكتور خالد شاطر جدًا مع الأطفال وصبور.")
        };
        foreach (var rv in reviewSpecs)
        {
            var appt = appointments[rv.Code];
            if (!await db.Reviews.AnyAsync(x => x.AppointmentId == appt.Id))
            {
                db.Reviews.Add(new Review
                {
                    AppointmentId = appt.Id,
                    PatientId = appt.PatientId,
                    DoctorId = appt.DoctorId,
                    Rating = rv.Rating,
                    Comment = rv.Comment,
                    IsVisible = true
                });
                await db.SaveChangesAsync();
            }
        }

        // ── 11. Sample Notifications ─────────────────────────────────────────
        var pat1User = await userManager.FindByEmailAsync("patient1@shefaa.local");
        var doc1User = await userManager.FindByEmailAsync("doctor1@shefaa.local");

        if (pat1User != null && !await db.Notifications.AnyAsync(n => n.UserId == pat1User.Id))
        {
            db.Notifications.AddRange(
                new Notification
                {
                    UserId = pat1User.Id,
                    Type = NotificationType.AppointmentConfirmed,
                    Title = "تم تأكيد موعدك",
                    Message = "تم تأكيد موعدك مع د. أحمد منصور في عيادة النور التخصصية.",
                    ActionUrl = "/patient/appointments",
                    AppointmentId = appointments["SHF-DEMO-05"].Id,
                    IsRead = false,
                    SentAt = DateTime.UtcNow.AddHours(-2)
                },
                new Notification
                {
                    UserId = pat1User.Id,
                    Type = NotificationType.PrescriptionReady,
                    Title = "الروشتة الطبية جاهزة",
                    Message = "تم إضافة السجل الطبي والروشتة الخاصة بزيارتك الأخيرة.",
                    ActionUrl = "/patient/medical-records",
                    AppointmentId = appointments["SHF-DEMO-01"].Id,
                    IsRead = false,
                    SentAt = DateTime.UtcNow.AddDays(-1)
                }
            );
            await db.SaveChangesAsync();
        }

        if (doc1User != null && !await db.Notifications.AnyAsync(n => n.UserId == doc1User.Id))
        {
            db.Notifications.Add(new Notification
            {
                UserId = doc1User.Id,
                Type = NotificationType.AppointmentCreated,
                Title = "حجز جديد اليوم",
                Message = "لديك 3 مواعيد مؤكدة اليوم في عيادة النور التخصصية.",
                ActionUrl = "/doctor/appointments",
                AppointmentId = appointments["SHF-DEMO-05"].Id,
                IsRead = false,
                SentAt = DateTime.UtcNow.AddHours(-1)
            });
            await db.SaveChangesAsync();
        }

        logger.LogInformation("DemoDataSeeder completed successfully!");
    }
}
