using Shefaa.Domain.Common;
using Shefaa.Domain.Specialties;

namespace Shefaa.Domain.Clinics;

/// <summary>
/// Join entity linking a medical facility (Clinic) to one or more medical specialties.
/// </summary>
public class ClinicSpecialty : BaseEntity
{
    public int ClinicId { get; set; }
    public Clinic Clinic { get; set; } = null!;

    public int SpecialtyId { get; set; }
    public Specialty Specialty { get; set; } = null!;
}
