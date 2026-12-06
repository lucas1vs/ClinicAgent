using ClinicAgent.Domain.Entities;

namespace ClinicAgent.API.DTOs.Clinics;

public sealed record ClinicResponse(
    Guid ClinicId,
    string Name,
    string PhoneNumber,
    string Address,
    string TimeZoneId,
    string? PixKey,
    string? Information,
    bool IsActive)
{
    public static ClinicResponse From(Clinic clinic) => new(
        clinic.ClinicId, clinic.Name, clinic.PhoneNumber, clinic.Address,
        clinic.TimeZoneId, clinic.PixKey, clinic.Information, clinic.IsActive);
}
