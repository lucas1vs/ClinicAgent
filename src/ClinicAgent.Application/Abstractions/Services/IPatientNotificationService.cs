namespace ClinicAgent.Application.Abstractions.Services;

// Envia mensagens ao paciente (no MVP, pelo WhatsApp).
public interface IPatientNotificationService
{
    Task NotifyAppointmentCancelledByClinicAsync(
        Guid appointmentId,
        CancellationToken cancellationToken = default);
}
