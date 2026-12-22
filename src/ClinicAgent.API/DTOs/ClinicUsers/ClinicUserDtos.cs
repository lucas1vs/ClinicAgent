using System.Text.Json.Serialization;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.API.DTOs.ClinicUsers;

// Role: "ClinicAdmin" ou "Receptionist". A clínica nunca vem do corpo.
public sealed class CreateClinicUserRequest
{
    public string Email { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;

    [JsonConverter(typeof(JsonStringEnumConverter<ClinicRole>))]
    public ClinicRole Role { get; init; }
}

public sealed class AssociateClinicUserRequest
{
    public string Email { get; init; } = string.Empty;

    [JsonConverter(typeof(JsonStringEnumConverter<ClinicRole>))]
    public ClinicRole Role { get; init; }
}

public sealed class ChangeClinicUserRoleRequest
{
    [JsonConverter(typeof(JsonStringEnumConverter<ClinicRole>))]
    public ClinicRole Role { get; init; }
}

public sealed record ClinicUserResponse(
    Guid UserId, string Email, string FullName, string Role, bool IsActive, DateTime CreatedAt)
{
    public static ClinicUserResponse From(ClinicUser user) => new(
        user.UserId, user.Email, user.FullName, user.Role.ToString(), user.IsActive, user.CreatedAt);
}
