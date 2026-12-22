using ClinicAgent.API.DTOs.Patients;
using ClinicAgent.API.Security;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Application.UseCases.Patients;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

[ApiController]
[Route("api/patients")]
[Authorize(Policy = ClinicPolicies.Staff)]
public sealed class PatientsController : ControllerBase
{
    [HttpGet("{patientId:guid}")]
    [ProducesResponseType(typeof(PatientResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PatientResponse>> GetById(
        Guid patientId,
        [FromServices] IPatientRepository repository)
    {
        var patient = await repository.GetByIdAsync(patientId);

        return patient is null ? NotFound() : Ok(PatientResponse.From(patient));
    }

    // Cadastro do paciente: cria o cadastro e envia o código de confirmação por e-mail.
    [HttpPost("register")]
    [ProducesResponseType(typeof(RegisterPatientResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RegisterPatientResponse>> Register(
        [FromBody] RegisterPatientRequest request,
        [FromServices] ICurrentUser currentUser,
        [FromServices] RegisterPatientUseCase useCase)
    {
        var result = await useCase.ExecuteAsync(new RegisterPatientCommand(
            currentUser.ClinicId,
            request.PhoneNumber,
            request.FirstName,
            request.LastName,
            request.Cpf,
            request.Email,
            request.BirthDate,
            request.PrivacyNoticeAccepted));

        return CreatedAtAction(
            nameof(GetById),
            new { patientId = result.PatientId },
            new RegisterPatientResponse(result.PatientId, result.ContactId, result.EmailVerificationId));
    }

    [HttpPost("verify-email")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> VerifyEmail(
        [FromBody] VerifyEmailRequest request,
        [FromServices] VerifyPatientEmailUseCase useCase)
    {
        await useCase.ExecuteAsync(request.EmailVerificationId, request.Code);

        return NoContent();
    }

    [HttpPost("resend-email-code")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ResendEmailCode(
        [FromBody] ResendEmailCodeRequest request,
        [FromServices] ResendPatientEmailCodeUseCase useCase)
    {
        await useCase.ExecuteAsync(request.EmailVerificationId);

        return NoContent();
    }

    // Aceite do aviso de privacidade de um paciente que já tem cadastro na clínica.
    [HttpPost("{patientId:guid}/privacy-acceptance")]
    [ProducesResponseType(typeof(PatientResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PatientResponse>> AcceptPrivacyNotice(
        Guid patientId,
        [FromBody] AcceptPrivacyNoticeRequest request,
        [FromServices] AcceptPrivacyNoticeUseCase useCase) =>
        Ok(PatientResponse.From(await useCase.ExecuteAsync(patientId, request.Accepted)));

    // Responsável cadastra um dependente menor de idade.
    [HttpPost("dependents")]
    [ProducesResponseType(typeof(PatientResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PatientResponse>> RegisterDependent(
        [FromBody] RegisterDependentRequest request,
        [FromServices] ICurrentUser currentUser,
        [FromServices] RegisterDependentUseCase useCase,
        [FromServices] IPatientRepository repository)
    {
        var dependentId = await useCase.ExecuteAsync(new RegisterDependentCommand(
            currentUser.ClinicId,
            request.GuardianContactId,
            request.FirstName,
            request.LastName,
            request.Cpf,
            request.BirthDate));

        var dependent = await repository.GetByIdAsync(dependentId);

        return CreatedAtAction(nameof(GetById), new { patientId = dependentId }, PatientResponse.From(dependent!));
    }
}
