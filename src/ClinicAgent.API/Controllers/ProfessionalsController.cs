using ClinicAgent.API.DTOs.Appointments;
using ClinicAgent.API.DTOs.Professionals;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Application.UseCases.Professionals;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

[ApiController]
[Route("api/professionals")]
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

    [HttpPut("{professionalId:guid}/google-calendar")]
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
    public async Task<ActionResult<IEnumerable<AppointmentResponse>>> ListAppointments(
        Guid professionalId,
        [FromQuery] DateTime from,
        [FromQuery] DateTime to,
        [FromServices] IAppointmentRepository repository)
    {
        if (to <= from)
            return BadRequest("O fim do período deve ser depois do início.");

        if (to - from > TimeSpan.FromDays(62))
            return BadRequest("Consulte no máximo 62 dias por vez.");

        var appointments = await repository.ListByProfessionalAsync(
            professionalId, from.ToUniversalTime(), to.ToUniversalTime());

        return Ok(appointments.Select(AppointmentResponse.From));
    }
}
