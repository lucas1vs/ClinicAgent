using ClinicAgent.API.DTOs.Auth;
using ClinicAgent.API.Security;
using ClinicAgent.Application.UseCases.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

[ApiController]
[Route("api/auth")]
[Authorize(Policy = ClinicPolicies.Staff)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuthController : ControllerBase
{
    // Entra numa clínica. Para trabalhar em outra, faça login de novo com o id dela.
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Login(
        [FromBody] LoginRequest request,
        [FromServices] LoginUseCase useCase) =>
        Ok(AuthResponse.From(await useCase.ExecuteAsync(request.Email, request.Password, request.ClinicId)));

    // Troca o refresh token por um novo par. O token enviado deixa de valer.
    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Refresh(
        [FromBody] RefreshRequest request,
        [FromServices] RefreshSessionUseCase useCase) =>
        Ok(AuthResponse.From(await useCase.ExecuteAsync(request.RefreshToken)));

    // Encerra a sessão atual (token de acesso e de renovação).
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout([FromServices] LogoutUseCase useCase)
    {
        await useCase.ExecuteAsync();

        return NoContent();
    }

    // Encerra todas as sessões do usuário, em todos os aparelhos e clínicas.
    [HttpPost("logout-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> LogoutAll([FromServices] LogoutUseCase useCase)
    {
        await useCase.ExecuteAsync(everywhere: true);

        return NoContent();
    }

    // Troca a própria senha e encerra as outras sessões.
    [HttpPost("change-password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequest request,
        [FromServices] ChangePasswordUseCase useCase)
    {
        await useCase.ExecuteAsync(request.CurrentPassword, request.NewPassword);

        return NoContent();
    }
}
