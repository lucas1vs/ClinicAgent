using ClinicAgent.API.DTOs.Patients;
using ClinicAgent.API.DTOs.Privacy;
using ClinicAgent.API.Security;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Application.UseCases.Patients;
using ClinicAgent.Application.UseCases.Privacy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

// Aviso de privacidade: o administrador publica versões e a equipe consulta. De propósito não existe rota que
// registre aceite, para nenhum papel: ele só nasce da resposta do paciente na conversa.
[ApiController]
[Route("api")]
[Authorize(Policy = ClinicPolicies.Staff)]
public sealed class PrivacyController : ControllerBase
{
    private const int MaxPageSize = 100;

    // Todas as versões publicadas, da mais nova para a mais antiga.
    [HttpGet("clinics/{clinicId:guid}/privacy-notices")]
    [ProducesResponseType(typeof(IEnumerable<PrivacyNoticeResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<PrivacyNoticeResponse>>> ListNotices(
        Guid clinicId,
        [FromServices] IPrivacyRepository repository) =>
        Ok((await repository.ListNoticesAsync(clinicId)).Select(PrivacyNoticeResponse.From));

    // Publica uma versão nova. Uma versão publicada não pode ser editada nem apagada.
    [HttpPost("clinics/{clinicId:guid}/privacy-notices")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(typeof(PrivacyNoticeResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PrivacyNoticeResponse>> Publish(
        Guid clinicId,
        [FromBody] PublishPrivacyNoticeRequest request,
        [FromServices] ICurrentUser currentUser,
        [FromServices] PublishPrivacyNoticeUseCase useCase)
    {
        var notice = await useCase.ExecuteAsync(clinicId, request.Content, currentUser.UserId);

        return CreatedAtAction(nameof(ListNotices), new { clinicId }, PrivacyNoticeResponse.From(notice));
    }

    // Pacientes ativos sem aceite da versão vigente. Sem aviso publicado, a lista vem vazia. Com o texto vigente
    // adulterado, 409: a pendência não é dos pacientes, e a clínica precisa publicar uma nova versão.
    [HttpGet("clinics/{clinicId:guid}/privacy-pending")]
    [ProducesResponseType(typeof(IEnumerable<PendingPrivacyResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IEnumerable<PendingPrivacyResponse>>> ListPending(
        Guid clinicId,
        [FromServices] IPrivacyRepository repository,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50)
    {
        if (skip < 0 || take is < 1 or > MaxPageSize)
            throw new ArgumentException($"Use skip a partir de 0 e take de 1 a {MaxPageSize}.");

        var notice = await repository.GetCurrentNoticeAsync(clinicId);

        if (notice is { HasIntactContent: false })
            throw new InvalidOperationException(
                "O texto do aviso vigente foi alterado fora do sistema. Publique uma nova versão.");

        return notice is null
            ? Ok(Array.Empty<PendingPrivacyResponse>())
            : Ok((await repository.ListPatientsWithoutAcceptanceAsync(notice, skip, take)).Select(PendingPrivacyResponse.From));
    }

    // Situação do paciente na versão vigente e histórico de manifestações.
    [HttpGet("patients/{patientId:guid}/privacy")]
    [ProducesResponseType(typeof(PatientPrivacyResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PatientPrivacyResponse>> GetPatientPrivacy(
        Guid patientId,
        [FromServices] ICurrentUser currentUser,
        [FromServices] GetPatientPrivacyUseCase useCase) =>
        Ok(PatientPrivacyResponse.From(await useCase.ExecuteAsync(currentUser.ClinicId, patientId)));

    // Responsável legal de um dependente cadastrado antes de essa informação existir.
    [HttpPut("patients/{patientId:guid}/guardian")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AssignGuardian(
        Guid patientId,
        [FromBody] AssignGuardianRequest request,
        [FromServices] ICurrentUser currentUser,
        [FromServices] AssignGuardianUseCase useCase)
    {
        await useCase.ExecuteAsync(currentUser.ClinicId, patientId, request.GuardianPatientId, request.Relationship);

        return NoContent();
    }
}
