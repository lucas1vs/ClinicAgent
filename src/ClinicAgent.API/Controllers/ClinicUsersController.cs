using ClinicAgent.API.DTOs.ClinicUsers;
using ClinicAgent.API.Security;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.UseCases.ClinicUsers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

// Equipe da clínica. O {clinicId} da rota é conferido com o do token pelo ClinicRouteFilter.
[ApiController]
[Route("api/clinics/{clinicId:guid}/users")]
[Authorize(Policy = ClinicPolicies.ClinicAdmin)]
public sealed class ClinicUsersController : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<ClinicUserResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<ClinicUserResponse>>> List(
        Guid clinicId,
        [FromServices] IClinicMembershipRepository repository) =>
        Ok((await repository.ListByClinicAsync(clinicId)).Select(ClinicUserResponse.From));

    // Cria um usuário novo, já associado à clínica, com senha inicial.
    [HttpPost]
    [ProducesResponseType(typeof(ClinicUserResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClinicUserResponse>> Create(
        Guid clinicId,
        [FromBody] CreateClinicUserRequest request,
        [FromServices] CreateClinicUserUseCase useCase)
    {
        var user = await useCase.ExecuteAsync(
            clinicId, request.Email, request.FullName, request.Password, request.Role);

        return Created($"/api/clinics/{clinicId}/users", ClinicUserResponse.From(user));
    }

    // Associa um usuário que já existe, ou reativa uma associação desativada.
    [HttpPost("associations")]
    [ProducesResponseType(typeof(ClinicUserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClinicUserResponse>> Associate(
        Guid clinicId,
        [FromBody] AssociateClinicUserRequest request,
        [FromServices] AssociateClinicUserUseCase useCase) =>
        Ok(ClinicUserResponse.From(await useCase.ExecuteAsync(clinicId, request.Email, request.Role)));

    [HttpPut("{userId:guid}/role")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ChangeRole(
        Guid clinicId,
        Guid userId,
        [FromBody] ChangeClinicUserRoleRequest request,
        [FromServices] ChangeClinicUserRoleUseCase useCase)
    {
        await useCase.ExecuteAsync(clinicId, userId, request.Role);

        return NoContent();
    }

    // Desativa a associação com esta clínica (não apaga o usuário) e encerra as sessões dele nela.
    [HttpDelete("{userId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Deactivate(
        Guid clinicId,
        Guid userId,
        [FromServices] DeactivateClinicUserUseCase useCase)
    {
        await useCase.ExecuteAsync(clinicId, userId);

        return NoContent();
    }
}
