using ClinicAgent.Application.Abstractions.Services;
using Microsoft.Extensions.Logging;

namespace ClinicAgent.Infrastructure.Services.Notifications;

// Provisório até a integração com o WhatsApp: só registra no log.
public class LoggingPatientNotificationService : IPatientNotificationService
{
    private readonly ILogger<LoggingPatientNotificationService> _logger;

    public LoggingPatientNotificationService(ILogger<LoggingPatientNotificationService> logger)
    {
        _logger = logger;
    }

    public Task SendAppointmentReminderAsync(
        Guid appointmentId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Lembrete de consulta pendente de envio. Consulta: {AppointmentId}",
            appointmentId);

        return Task.CompletedTask;
    }

    public Task NotifyAppointmentCancelledByClinicAsync(
        Guid appointmentId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Aviso de cancelamento pela clínica pendente de envio. Consulta: {AppointmentId}",
            appointmentId);

        return Task.CompletedTask;
    }
}
