using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Shefaa.Application.Common;
using Shefaa.Application.DTOs.Clinics;
using Shefaa.Application.Interfaces;
using Shefaa.Domain.Clinics;
using Shefaa.Domain.Enums;
using Shefaa.Domain.Identity;
using Shefaa.Infrastructure.Persistence;

namespace Shefaa.Infrastructure.Services;

public class ClinicService : IClinicService
{
    private readonly ShefaaDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<ApplicationRole> _roleManager;

    public ClinicService(
        ShefaaDbContext db,
        UserManager<ApplicationUser> userManager,
        RoleManager<ApplicationRole> roleManager)
    {
        _db = db;
        _userManager = userManager;
        _roleManager = roleManager;
    }

    public async Task<PagedResult<ClinicDto>> GetPagedAsync(int page, int pageSize, string? search, bool activeOnly, string? city, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _db.Clinics.AsNoTracking().AsQueryable();
        if (activeOnly) query = query.Where(c => c.IsActive);
        if (!string.IsNullOrWhiteSpace(city)) query = query.Where(c => c.City == city);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(c => c.Name.ToLower().Contains(term)
                || (c.NameAr != null && c.NameAr.ToLower().Contains(term))
                || (c.Address != null && c.Address.ToLower().Contains(term))
                || c.ClinicSpecialties.Any(cs => !cs.IsDeleted && (cs.Specialty.Name.ToLower().Contains(term) || (cs.Specialty.NameAr != null && cs.Specialty.NameAr.ToLower().Contains(term)))));
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderBy(c => c.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new ClinicDto
            {
                Id = c.Id,
                Name = c.Name,
                NameAr = c.NameAr,
                Description = c.Description,
                Address = c.Address,
                City = c.City,
                Governorate = c.Governorate,
                PhoneNumber = c.PhoneNumber,
                Email = c.Email,
                Website = c.Website,
                Latitude = c.Latitude,
                Longitude = c.Longitude,
                LogoUrl = c.LogoUrl,
                OpeningTime = c.OpeningTime == null ? null : c.OpeningTime.Value.ToString(@"hh\:mm"),
                ClosingTime = c.ClosingTime == null ? null : c.ClosingTime.Value.ToString(@"hh\:mm"),
                IsActive = c.IsActive,
                DoctorsCount = c.ClinicDoctors.Count(cd => !cd.IsDeleted),
                SpecialtyId = c.SpecialtyId,
                SpecialtyName = c.Specialty != null ? c.Specialty.Name : null,
                SpecialtyNameAr = c.Specialty != null ? c.Specialty.NameAr : null,
                SpecialtyIds = c.ClinicSpecialties.Where(cs => !cs.IsDeleted).Select(cs => cs.SpecialtyId).ToList(),
                Specialties = c.ClinicSpecialties.Where(cs => !cs.IsDeleted).Select(cs => new ClinicSpecialtyItemDto
                {
                    Id = cs.SpecialtyId,
                    Name = cs.Specialty.Name,
                    NameAr = cs.Specialty.NameAr
                }).ToList()
            })
            .ToListAsync(ct);

        foreach (var item in items) EnsureLegacySpecialtyIncluded(item);
        return new PagedResult<ClinicDto> { Items = items, TotalCount = total, Page = page, PageSize = pageSize };
    }

    public async Task<ClinicDto?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        var dto = await _db.Clinics.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new ClinicDto
            {
                Id = c.Id,
                Name = c.Name,
                NameAr = c.NameAr,
                Description = c.Description,
                Address = c.Address,
                City = c.City,
                Governorate = c.Governorate,
                PhoneNumber = c.PhoneNumber,
                Email = c.Email,
                Website = c.Website,
                Latitude = c.Latitude,
                Longitude = c.Longitude,
                LogoUrl = c.LogoUrl,
                OpeningTime = c.OpeningTime == null ? null : c.OpeningTime.Value.ToString(@"hh\:mm"),
                ClosingTime = c.ClosingTime == null ? null : c.ClosingTime.Value.ToString(@"hh\:mm"),
                IsActive = c.IsActive,
                DoctorsCount = c.ClinicDoctors.Count(cd => !cd.IsDeleted),
                SpecialtyId = c.SpecialtyId,
                SpecialtyName = c.Specialty != null ? c.Specialty.Name : null,
                SpecialtyNameAr = c.Specialty != null ? c.Specialty.NameAr : null,
                SpecialtyIds = c.ClinicSpecialties.Where(cs => !cs.IsDeleted).Select(cs => cs.SpecialtyId).ToList(),
                Specialties = c.ClinicSpecialties.Where(cs => !cs.IsDeleted).Select(cs => new ClinicSpecialtyItemDto
                {
                    Id = cs.SpecialtyId,
                    Name = cs.Specialty.Name,
                    NameAr = cs.Specialty.NameAr
                }).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (dto != null) EnsureLegacySpecialtyIncluded(dto);
        return dto;
    }

    public async Task<ClinicDto?> GetByOwnerUserIdAsync(string userId, CancellationToken ct = default)
    {
        var dto = await _db.Clinics.AsNoTracking()
            .Where(c => c.OwnerUserId == userId && !c.IsDeleted)
            .Select(c => new ClinicDto
            {
                Id = c.Id,
                Name = c.Name,
                NameAr = c.NameAr,
                Description = c.Description,
                Address = c.Address,
                City = c.City,
                Governorate = c.Governorate,
                PhoneNumber = c.PhoneNumber,
                Email = c.Email,
                Website = c.Website,
                Latitude = c.Latitude,
                Longitude = c.Longitude,
                LogoUrl = c.LogoUrl,
                OpeningTime = c.OpeningTime == null ? null : c.OpeningTime.Value.ToString(@"hh\:mm"),
                ClosingTime = c.ClosingTime == null ? null : c.ClosingTime.Value.ToString(@"hh\:mm"),
                IsActive = c.IsActive,
                DoctorsCount = c.ClinicDoctors.Count(cd => !cd.IsDeleted),
                SpecialtyId = c.SpecialtyId,
                SpecialtyName = c.Specialty != null ? c.Specialty.Name : null,
                SpecialtyNameAr = c.Specialty != null ? c.Specialty.NameAr : null,
                SpecialtyIds = c.ClinicSpecialties.Where(cs => !cs.IsDeleted).Select(cs => cs.SpecialtyId).ToList(),
                Specialties = c.ClinicSpecialties.Where(cs => !cs.IsDeleted).Select(cs => new ClinicSpecialtyItemDto
                {
                    Id = cs.SpecialtyId,
                    Name = cs.Specialty.Name,
                    NameAr = cs.Specialty.NameAr
                }).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (dto != null) EnsureLegacySpecialtyIncluded(dto);
        return dto;
    }

    public async Task<ApiResponse<ClinicDto>> CreateAsync(CreateClinicRequest request, string currentUserId, CancellationToken ct = default)
    {
        var specialtyIds = NormalizeSpecialtyIds(request.SpecialtyIds, request.SpecialtyId);
        var entity = new Clinic
        {
            Name = request.Name.Trim(),
            NameAr = request.NameAr?.Trim(),
            Description = request.Description,
            Address = request.Address?.Trim(),
            City = request.City,
            Governorate = request.Governorate,
            PhoneNumber = request.PhoneNumber,
            Email = request.Email,
            Website = request.Website,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            LogoUrl = request.LogoUrl,
            SpecialtyId = specialtyIds.Count > 0 ? specialtyIds[0] : null,
            IsActive = true,
            OwnerUserId = currentUserId
        };
        _db.Clinics.Add(entity);
        await _db.SaveChangesAsync(ct);

        await SyncClinicSpecialtiesAsync(entity.Id, specialtyIds, ct);

        var dto = await GetByIdAsync(entity.Id, ct);
        return ApiResponse<ClinicDto>.Ok(dto!, "Medical facility created.");
    }

    public async Task<IReadOnlyList<ClinicStaffDto>> GetClinicStaffAsync(int clinicId, CancellationToken ct = default)
    {
        return await _db.ClinicStaff.AsNoTracking()
            .Where(s => s.ClinicId == clinicId && !s.IsDeleted)
            .Select(s => new ClinicStaffDto
            {
                Id = s.Id,
                UserId = s.UserId,
                FullName = s.User!.FirstName + " " + s.User.LastName,
                Email = s.User.Email ?? string.Empty,
                PhoneNumber = s.User.PhoneNumber,
                ClinicId = s.ClinicId,
                ClinicName = s.Clinic!.Name,
                Position = s.Position,
                Role = s.Role,
                IsActive = s.IsActive
            })
            .OrderBy(s => s.FullName)
            .ToListAsync(ct);
    }

    public async Task<ApiResponse<ClinicStaffDto>> AddStaffAsync(int clinicId, CreateClinicStaffRequest request, string currentUserId, CancellationToken ct = default)
    {
        var clinic = await _db.Clinics.FirstOrDefaultAsync(c => c.Id == clinicId && !c.IsDeleted, ct);
        if (clinic == null) return ApiResponse<ClinicStaffDto>.Fail("Clinic not found.", "CLINIC_NOT_FOUND");

        if (!await _roleManager.RoleExistsAsync("ClinicStaff"))
            return ApiResponse<ClinicStaffDto>.Fail("ClinicStaff role is not configured.", "ROLE_NOT_FOUND");

        if (await _userManager.FindByEmailAsync(request.Email) != null)
            return ApiResponse<ClinicStaffDto>.Fail("Email already registered.", "EMAIL_TAKEN");

        var user = new ApplicationUser
        {
            UserName = request.Email,
            Email = request.Email,
            FirstName = request.FirstName,
            LastName = request.LastName,
            PhoneNumber = request.PhoneNumber,
            Gender = request.Gender,
            DateOfBirth = request.DateOfBirth,
            UserType = UserType.ClinicStaff,
            EmailConfirmed = true,
            IsActive = request.IsActive,
            CreatedBy = currentUserId
        };

        ClinicStaff? entity = null;
        ApiResponse<ClinicStaffDto>? earlyFailure = null;
        var strategy = _db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            try
            {
                var userResult = await _userManager.CreateAsync(user, request.Password);
                if (!userResult.Succeeded)
                {
                    await tx.RollbackAsync(ct);
                    earlyFailure = ApiResponse<ClinicStaffDto>.Fail("User creation failed.", userResult.Errors.Select(e => e.Description).ToArray());
                    return;
                }

                var roleResult = await _userManager.AddToRoleAsync(user, "ClinicStaff");
                if (!roleResult.Succeeded)
                {
                    await tx.RollbackAsync(ct);
                    earlyFailure = ApiResponse<ClinicStaffDto>.Fail("Role assignment failed.", roleResult.Errors.Select(e => e.Description).ToArray());
                    return;
                }

                entity = new ClinicStaff
                {
                    UserId = user.Id,
                    ClinicId = clinicId,
                    Position = request.Position.Trim(),
                    Role = request.Role,
                    IsActive = request.IsActive,
                    CreatedBy = currentUserId
                };
                _db.ClinicStaff.Add(entity);
                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        });
        if (earlyFailure != null) return earlyFailure;

        var dto = await _db.ClinicStaff.AsNoTracking()
            .Where(s => s.Id == entity!.Id)
            .Select(s => new ClinicStaffDto
            {
                Id = s.Id,
                UserId = s.UserId,
                FullName = s.User!.FirstName + " " + s.User.LastName,
                Email = s.User.Email ?? string.Empty,
                PhoneNumber = s.User.PhoneNumber,
                ClinicId = s.ClinicId,
                ClinicName = s.Clinic!.Name,
                Position = s.Position,
                Role = s.Role,
                IsActive = s.IsActive
            })
            .FirstAsync(ct);

        return ApiResponse<ClinicStaffDto>.Ok(dto, "Clinic staff created.");
    }

    public async Task<ApiResponse> RemoveStaffAsync(int clinicId, int staffId, CancellationToken ct = default)
    {
        var entity = await _db.ClinicStaff.FirstOrDefaultAsync(x => x.Id == staffId && x.ClinicId == clinicId, ct);
        if (entity == null) return ApiResponse.Fail("Clinic staff not found.", "NOT_FOUND");
        entity.IsDeleted = true;
        entity.IsActive = false;
        entity.DeletedAt = DateTime.UtcNow;

        var linkedUser = await _userManager.FindByIdAsync(entity.UserId);
        if (linkedUser != null)
        {
            linkedUser.IsActive = false;
            linkedUser.UpdatedAt = DateTime.UtcNow;
            await _userManager.UpdateAsync(linkedUser);
        }

        await _db.SaveChangesAsync(ct);
        return ApiResponse.Ok("Clinic staff removed.");
    }

    public async Task<bool> CanUserManageClinicAsync(int clinicId, string userId, bool allowStaff = false, CancellationToken ct = default)
    {
        var isOwner = await _db.Clinics.AsNoTracking()
            .AnyAsync(c => c.Id == clinicId && c.OwnerUserId == userId, ct);
        if (isOwner) return true;

        if (allowStaff)
        {
            return await _db.ClinicStaff.AsNoTracking()
                .AnyAsync(s => s.ClinicId == clinicId && s.UserId == userId && s.IsActive && !s.IsDeleted, ct);
        }

        return false;
    }

    public async Task<ApiResponse<ClinicDto>> UpdateAsync(int id, UpdateClinicRequest request, CancellationToken ct = default)
    {
        var entity = await _db.Clinics.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity == null) return ApiResponse<ClinicDto>.Fail("Clinic not found.", "NOT_FOUND");

        entity.Name = request.Name.Trim();
        entity.NameAr = request.NameAr?.Trim();
        entity.Description = request.Description;
        entity.Address = request.Address?.Trim();
        entity.City = request.City;
        entity.Governorate = request.Governorate;
        entity.PhoneNumber = request.PhoneNumber;
        entity.Email = request.Email;
        entity.Website = request.Website;
        entity.Latitude = request.Latitude;
        entity.Longitude = request.Longitude;
        entity.LogoUrl = request.LogoUrl;
        var specialtyIds = NormalizeSpecialtyIds(request.SpecialtyIds, request.SpecialtyId);
        entity.SpecialtyId = specialtyIds.Count > 0 ? specialtyIds[0] : null;
        entity.IsActive = request.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        await SyncClinicSpecialtiesAsync(id, specialtyIds, ct);

        var dto = await GetByIdAsync(id, ct);
        return ApiResponse<ClinicDto>.Ok(dto!, "Medical facility updated.");
    }

    private static List<int> NormalizeSpecialtyIds(List<int>? specialtyIds, int? fallbackSpecialtyId)
    {
        var result = new List<int>();
        if (specialtyIds != null)
        {
            foreach (var sid in specialtyIds)
            {
                if (sid > 0 && !result.Contains(sid)) result.Add(sid);
            }
        }
        if (fallbackSpecialtyId.HasValue && fallbackSpecialtyId.Value > 0 && !result.Contains(fallbackSpecialtyId.Value))
        {
            result.Insert(0, fallbackSpecialtyId.Value);
        }
        return result;
    }

    private static void EnsureLegacySpecialtyIncluded(ClinicDto dto)
    {
        if (dto.Specialties.Count == 0 && dto.SpecialtyId.HasValue && (!string.IsNullOrEmpty(dto.SpecialtyName) || !string.IsNullOrEmpty(dto.SpecialtyNameAr)))
        {
            dto.Specialties.Add(new ClinicSpecialtyItemDto
            {
                Id = dto.SpecialtyId.Value,
                Name = dto.SpecialtyName ?? string.Empty,
                NameAr = dto.SpecialtyNameAr
            });
            if (!dto.SpecialtyIds.Contains(dto.SpecialtyId.Value))
            {
                dto.SpecialtyIds.Add(dto.SpecialtyId.Value);
            }
        }
    }

    private async Task SyncClinicSpecialtiesAsync(int clinicId, List<int> desiredIds, CancellationToken ct)
    {
        var existing = await _db.ClinicSpecialties.IgnoreQueryFilters()
            .Where(cs => cs.ClinicId == clinicId)
            .ToListAsync(ct);

        var desiredSet = desiredIds.ToHashSet();

        foreach (var row in existing)
        {
            if (desiredSet.Contains(row.SpecialtyId))
            {
                if (row.IsDeleted)
                {
                    row.IsDeleted = false;
                    row.DeletedAt = null;
                }
            }
            else if (!row.IsDeleted)
            {
                row.IsDeleted = true;
                row.DeletedAt = DateTime.UtcNow;
            }
        }

        var existingIds = existing.Select(e => e.SpecialtyId).ToHashSet();
        foreach (var sid in desiredIds)
        {
            if (!existingIds.Contains(sid))
            {
                _db.ClinicSpecialties.Add(new ClinicSpecialty
                {
                    ClinicId = clinicId,
                    SpecialtyId = sid
                });
            }
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task<ApiResponse> DeleteAsync(int id, CancellationToken ct = default)
    {
        var entity = await _db.Clinics.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity == null) return ApiResponse.Fail("Clinic not found.", "NOT_FOUND");
        entity.IsDeleted = true;
        entity.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ApiResponse.Ok("Clinic deleted.");
    }

    public async Task<IReadOnlyList<ClinicDoctorDto>> GetClinicDoctorsAsync(int clinicId, CancellationToken ct = default)
    {
        return await _db.ClinicDoctors.AsNoTracking()
            .Where(cd => cd.ClinicId == clinicId && !cd.Doctor.IsDeleted)
            .Select(cd => new ClinicDoctorDto
            {
                Id = cd.Id,
                DoctorId = cd.DoctorId,
                DoctorName = cd.Doctor!.User!.FirstName + " " + cd.Doctor.User.LastName,
                SpecialtyName = cd.Doctor.Specialty!.Name,
                ConsultationFee = cd.ConsultationFee,
                IsPrimary = cd.IsPrimary
            })
            .ToListAsync(ct);
    }

    public async Task<ApiResponse<ClinicDoctorDto>> AddDoctorAsync(int clinicId, AddDoctorToClinicRequest request, CancellationToken ct = default)
    {
        var clinic = await _db.Clinics.AnyAsync(c => c.Id == clinicId, ct);
        if (!clinic) return ApiResponse<ClinicDoctorDto>.Fail("Clinic not found.", "CLINIC_NOT_FOUND");

        var doctor = await _db.Doctors.AnyAsync(d => d.Id == request.DoctorId, ct);
        if (!doctor) return ApiResponse<ClinicDoctorDto>.Fail("Doctor not found.", "DOCTOR_NOT_FOUND");

        var existing = await _db.ClinicDoctors.IgnoreQueryFilters()
            .FirstOrDefaultAsync(cd => cd.ClinicId == clinicId && cd.DoctorId == request.DoctorId, ct);
        if (existing != null)
        {
            existing.ConsultationFee = request.ConsultationFee ?? existing.ConsultationFee;
            existing.IsPrimary = request.IsPrimary;
            existing.IsDeleted = false;
            existing.DeletedAt = null;
        }
        else
        {
            existing = new ClinicDoctor
            {
                ClinicId = clinicId,
                DoctorId = request.DoctorId,
                ConsultationFee = request.ConsultationFee,
                IsPrimary = request.IsPrimary
            };
            _db.ClinicDoctors.Add(existing);
        }
        await _db.SaveChangesAsync(ct);

        var dto = await _db.ClinicDoctors.AsNoTracking()
            .Where(cd => cd.Id == existing.Id)
            .Select(cd => new ClinicDoctorDto
            {
                Id = cd.Id,
                DoctorId = cd.DoctorId,
                DoctorName = cd.Doctor!.User!.FirstName + " " + cd.Doctor.User.LastName,
                SpecialtyName = cd.Doctor.Specialty!.Name,
                ConsultationFee = cd.ConsultationFee,
                IsPrimary = cd.IsPrimary
            })
            .FirstAsync(ct);
        return ApiResponse<ClinicDoctorDto>.Ok(dto, "Doctor added to clinic.");
    }

    public async Task<ApiResponse> RemoveDoctorAsync(int clinicId, int doctorId, CancellationToken ct = default)
    {
        var cd = await _db.ClinicDoctors.FirstOrDefaultAsync(x => x.ClinicId == clinicId && x.DoctorId == doctorId, ct);
        if (cd == null) return ApiResponse.Fail("Doctor not linked to this clinic.", "NOT_FOUND");
        cd.IsDeleted = true;
        cd.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ApiResponse.Ok("Doctor removed from clinic.");
    }
}