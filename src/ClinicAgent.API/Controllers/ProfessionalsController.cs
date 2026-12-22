using ClinicAgent.API.DTOs.Appointments;
using ClinicAgent.API.DTOs.GoogleCalendar;
using ClinicAgent.API.Infrastructure;
using ClinicAgent.API.DTOs.Professionals;
using ClinicAgent.API.Security;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Application.UseCases.Professionals;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

[ApiController]
[Route("api/professionals")]
[Authorize(Policy = ClinicPolicies.Staff)]
public sealed class ProfessionalsController : ControllerBase
{
    [HttpGet("{professionalId:guid}")]
    [ProducesResponseType(typeof(ProfessionalResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProfessionalResponse>> GetById(
        Guid professionalId,
        [FromServices] IProfessionalRepository repository)
    {
        var professional = await repository.GetByIdWithWorkingHoursAsync(professionalId);

        return professional is null ? NotFound() : Ok(ProfessionalResponse.From(professional));
    }

    // Substitui o expediente semanal inteiro.
    [HttpPut("{professionalId:guid}/working-hours")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(typeof(IEnumerable<WorkingHoursResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<WorkingHoursResponse>>> UpdateWorkingHours(
        Guid professionalId,
        [FromBody] IReadOnlyCollection<WorkingHoursRequest> request,
        [FromServices] UpdateWorkingHoursUseCase useCase)
    {
        var ranges = await useCase.ExecuteAsync(
            professionalId,
            request.Select(r => new WorkingHoursData(r.DayOfWeek, r.StartTime, r.EndTime)).ToList());

        return Ok(ranges
            .OrderBy(w => w.DayOfWeek).ThenBy(w => w.StartTime)
            .Select(WorkingHoursResponse.From));
    }

    // Gera o link "Conectar Google Agenda": a clínica abre, entra com a conta Google dela e autoriza.
    [HttpGet("{professionalId:guid}/google-calendar/connect")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(typeof(GoogleCalendarConnectResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<GoogleCalendarConnectResponse>> ConnectGoogleCalendar(
        Guid professionalId,
        [FromServices] GoogleCalendarConnectState connectState,
        [FromServices] StartGoogleCalendarConnectionUseCase useCase)
    {
        var url = await useCase.ExecuteAsync(
            professionalId, connectState.RedirectUri(Request), connectState.Create(professionalId));

        return Ok(new GoogleCalendarConnectResponse(url));
    }

    [HttpGet("{professionalId:guid}/google-calendar")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(typeof(GoogleCalendarStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<GoogleCalendarStatusResponse>> GetGoogleCalendarStatus(
        Guid professionalId,
        [FromServices] GetGoogleCalendarStatusUseCase useCase) =>
        Ok(GoogleCalendarStatusResponse.From(await useCase.ExecuteAsync(professionalId)));

    [HttpDelete("{professionalId:guid}/google-calendar")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DisconnectGoogleCalendar(
        Guid professionalId,
        [FromServices] DisconnectGoogleCalendarUseCase useCase,
        CancellationToken cancellationToken)
    {
        await useCase.ExecuteAsync(professionalId, cancellationToken);

        return NoContent();
    }

    // Escolhe outra agenda da conta conectada (ex.: uma agenda só da clínica). Padrão: "primary".
    [HttpPut("{professionalId:guid}/google-calendar")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> SetGoogleCalendar(
        Guid professionalId,
        [FromBody] SetGoogleCalendarRequest request,
        [FromServices] SetGoogleCalendarUseCase useCase)
    {
        await useCase.ExecuteAsync(professionalId, request.GoogleCalendarId);

        return NoContent();
    }

    // Horários livres para um serviço. Datas no fuso da clínica; horários devolvidos em UTC.
    [HttpGet("{professionalId:guid}/availability")]
    [ProducesResponseType(typeof(IEnumerable<TimeSlotResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<TimeSlotResponse>>> GetAvailability(
        Guid professionalId,
        [FromQuery] Guid serviceId,
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromServices] GetAvailableSlotsUseCase useCase)
    {
        var slots = await useCase.ExecuteAsync(professionalId, serviceId, from, to);

        return Ok(slots.Select(TimeSlotResponse.From));
    }

    // Agenda do profissional para a clínica (inclui quem não respondeu ao lembrete). Período em UTC.
    [HttpGet("{professionalId:guid}/appointments")]
    [ProducesResponseType(typeof(IEnumerable<AppointmentResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<AppointmentResponse>>> ListAppointments(
        Guid professionalId,
        [FromQuery] DateTime from,
        [FromQuery] DateTime to,
        [FromServices] IProfessionalRepository professionalRepository,
        [FromServices] IAppointmentRepository repository)
    {
        if (to <= from)
            return BadRequest("O fim do período deve ser depois do início.");

        if (to - from > TimeSpan.FromDays(62))
            return BadRequest("Consulte no máximo 62 dias por vez.");

        if (await professionalRepository.GetByIdAsync(professionalId) is null)
            return NotFound();

        var appointments = await repository.ListByProfessionalAsync(
            professionalId, from.ToUniversalTime(), to.ToUniversalTime());

        return Ok(appointments.Select(AppointmentResponse.From));
    }
}
