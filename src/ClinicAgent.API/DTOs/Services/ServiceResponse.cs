using ClinicAgent.Domain.Entities;

namespace ClinicAgent.API.DTOs.Services;

public sealed record ServiceResponse(
    Guid ServiceId,
    Guid ClinicId,
    string Name,
    string? Description,
    int DurationMinutes,
    decimal Price,
    bool IsActive)
{
    public static ServiceResponse From(Service service) => new(
        service.ServiceId, service.ClinicId, service.Name, service.Description,
        service.DurationMinutes, service.Price, service.IsActive);
}
