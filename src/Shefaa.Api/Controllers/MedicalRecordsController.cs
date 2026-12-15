using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shefaa.Application.Common;
using Shefaa.Application.DTOs.MedicalRecords;
using Shefaa.Application.Interfaces;

namespace Shefaa.Api.Controllers;

[ApiController]
[Route("api/medical-records")]
[Authorize]
public class MedicalRecordsController : ControllerBase
{
    private readonly IMedicalRecordService _svc;
    private readonly IDoctorService _doctors;
    private readonly IPatientService _patients;
    private readonly IAuditLogService _audit;

    public MedicalRecordsController(IMedicalRecordService svc, IDoctorService doctors, IPatientService patients, IAuditLogService audit)
    {
        _svc = svc;
        _doctors = doctors;
        _patients = patients;
        _audit = audit;
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id, CancellationToken ct)
    {
        var dto = await _svc.GetByIdAsync(id, ct);
        if (dto == null) return NotFound();

        if (!User.IsInRole("SystemAdmin") && !User.IsInRole("ClinicAdmin") && !User.IsInRole("ClinicStaff"))
        {
            var userId = User.GetUserId();
            if (userId == null) return Unauthorized();

            if (User.IsInRole("Patient"))
            {
                var patient = await _patients.GetByUserIdAsync(userId, ct);
                if (patient == null || dto.PatientId != patient.Id)
                    return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("You can only access your own medical records.", "FORBIDDEN"));
            }
            else if (User.IsInRole("Doctor"))
            {
                var doctor = await _doctors.GetByUserIdAsync(userId, ct);
                if (doctor == null || dto.DoctorId != doctor.Id)
                    return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("You can only access your own patients' medical records.", "FORBIDDEN"));
            }
        }

        await _audit.LogAsync("Read", "MedicalRecord", id.ToString(), $"Viewed medical record #{id} for patient #{dto.PatientId}", ct: ct);
        return Ok(dto);
    }

    [HttpGet("doctor/{doctorId:int}")]
    [Authorize(Roles = "Doctor,SystemAdmin,ClinicAdmin")]
    public async Task<IActionResult> GetByDoctorId(int doctorId, CancellationToken ct)
    {
        if (User.IsInRole("Doctor") && !User.IsInRole("SystemAdmin") && !User.IsInRole("ClinicAdmin"))
        {
            var userId = User.GetUserId();
            if (userId == null) return Unauthorized();
            var doctor = await _doctors.GetByUserIdAsync(userId, ct);
            if (doctor == null || doctor.Id != doctorId)
                return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("You can only view your own medical records.", "FORBIDDEN"));
        }

        var list = await _svc.GetByDoctorIdAsync(doctorId, ct);
        return Ok(list);
    }

    [HttpPost]
    [Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Create([FromBody] CreateMedicalRecordRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId == null) return Unauthorized();
        var result = await _svc.CreateAsync(request, userId, ct);
        if (result.Success)
            await _audit.LogAsync("Create", "MedicalRecord", result.Data!.Id.ToString(), $"Created medical record for appointment #{request.AppointmentId}", userId, ct: ct);
        return result.Success ? CreatedAtAction(nameof(GetById), new { id = result.Data!.Id }, result) : BadRequest(result);
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateMedicalRecordRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId == null) return Unauthorized();

        var existing = await _svc.GetByIdAsync(id, ct);
        if (existing == null) return NotFound();

        var doctor = await _doctors.GetByUserIdAsync(userId, ct);
        if (doctor == null || existing.DoctorId != doctor.Id)
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("Only the authoring doctor can update this medical record.", "FORBIDDEN"));

        var result = await _svc.UpdateAsync(id, request, ct);
        if (result.Success)
            await _audit.LogAsync("Update", "MedicalRecord", id.ToString(), $"Updated medical record #{id}", userId, ct: ct);
        return result.Success ? Ok(result) : BadRequest(result);
    }
}