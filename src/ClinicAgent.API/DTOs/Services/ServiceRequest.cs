namespace ClinicAgent.API.DTOs.Services;

public sealed class ServiceRequest
{
    public string Name { get; init; } = string.Empty;
    public int DurationMinutes { get; init; }
    public decimal Price { get; init; }
    public string? Description { get; init; }
    public bool IsActive { get; init; } = true;
}
