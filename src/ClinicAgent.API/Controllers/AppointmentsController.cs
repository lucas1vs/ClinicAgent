using ClinicAgent.API.DTOs.Appointments;
using ClinicAgent.API.Security;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.UseCases.Appointments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

[ApiController]
[Route("api/appointments")]
[Authorize(Policy = ClinicPolicies.Staff)]
public sealed class AppointmentsController : ControllerBase
{
    [HttpGet("{appointmentId:guid}")]
    [ProducesResponseType(typeof(AppointmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AppointmentResponse>> GetById(
        Guid appointmentId,
        [FromServices] IAppointmentRepository repository)
    {
        var appointment = await repository.GetByIdAsync(appointmentId);

        return appointment is null ? NotFound() : Ok(AppointmentResponse.From(appointment));
    }

    // Reserva o horário por 30 minutos (status Pending). Só a equipe usa esta rota: é ela quem resolve cadastros com o mesmo
    // nome, que o assistente não pode marcar.
    [HttpPost]
    [ProducesResponseType(typeof(AppointmentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AppointmentResponse>> Book(
        [FromBody] BookAppointmentRequest request,
        [FromServices] BookAppointmentUseCase useCase)
    {
        var appointment = await useCase.ExecuteAsync(new BookAppointmentCommand(
            request.PatientId,
            request.ContactId,
            request.ProfessionalId,
            request.ServiceId,
            request.StartAt,
            ChosenByStaff: true));

        return CreatedAtAction(
            nameof(GetById),
            new { appointmentId = appointment.AppointmentId },
            AppointmentResponse.From(appointment));
    }

    [HttpPost("{appointmentId:guid}/confirm")]
    [ProducesResponseType(typeof(AppointmentResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AppointmentResponse>> Confirm(
        Guid appointmentId,
        [FromBody] AppointmentContactRequest request,
        [FromServices] ConfirmAppointmentUseCase useCase)
    {
        var appointment = await useCase.ExecuteAsync(appointmentId, request.ContactId);

        return Ok(AppointmentResponse.From(appointment));
    }

    // Resposta ao lembrete de 24h: o paciente confirma que vai comparecer.
    [HttpPost("{appointmentId:guid}/attendance")]
    [ProducesResponseType(typeof(AppointmentResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AppointmentResponse>> ConfirmAttendance(
        Guid appointmentId,
        [FromBody] AppointmentContactRequest request,
        [FromServices] ConfirmAttendanceUseCase useCase)
    {
        var appointment = await useCase.ExecuteAsync(appointmentId, request.ContactId);

        return Ok(AppointmentResponse.From(appointment));
    }

    // Cancelamento pelo paciente (até 4 horas antes).
    [HttpPost("{appointmentId:guid}/cancel")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Cancel(
        Guid appointmentId,
        [FromBody] AppointmentContactRequest request,
        [FromServices] CancelAppointmentUseCase useCase)
    {
        await useCase.ExecuteAsync(appointmentId, request.ContactId);

        return NoContent();
    }

    // Cancelamento pela clínica (sem prazo; o paciente é avisado).
    [HttpPost("{appointmentId:guid}/cancel-by-clinic")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> CancelByClinic(
        Guid appointmentId,
        [FromServices] CancelAppointmentByClinicUseCase useCase)
    {
        await useCase.ExecuteAsync(appointmentId);

        return NoContent();
    }

    [HttpPost("{appointmentId:guid}/reschedule")]
    [ProducesResponseType(typeof(AppointmentResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AppointmentResponse>> Reschedule(
        Guid appointmentId,
        [FromBody] RescheduleAppointmentRequest request,
        [FromServices] RescheduleAppointmentUseCase useCase)
    {
        var appointment = await useCase.ExecuteAsync(appointmentId, request.ContactId, request.NewStartAt);

        return Ok(AppointmentResponse.From(appointment));
    }
}
