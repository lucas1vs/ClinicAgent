using ClinicAgent.Application.UseCases.Auth;

namespace ClinicAgent.API.DTOs.Auth;

public sealed record LoginRequest(string Email, string Password, Guid ClinicId);

public sealed record RefreshRequest(string RefreshToken);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string RefreshToken,
    DateTime SessionExpiresAt,
    Guid UserId,
    Guid ClinicId,
    string Role)
{
    public static AuthResponse From(AuthResult result) => new(
        result.AccessToken, result.AccessTokenExpiresAt, result.RefreshToken, result.SessionExpiresAt,
        result.UserId, result.ClinicId, result.Role.ToString());
}
