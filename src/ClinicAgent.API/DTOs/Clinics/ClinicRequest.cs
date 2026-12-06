namespace ClinicAgent.API.DTOs.Clinics;

public sealed class ClinicRequest
{
    public string Name { get; init; } = string.Empty;
    public string PhoneNumber { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public string? TimeZoneId { get; init; }
    public string? PixKey { get; init; }
    public string? Information { get; init; }
}
