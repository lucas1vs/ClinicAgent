using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Domain.Policies;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ClinicAgent.Application.UseCases.Jobs;

public sealed record ReminderRunResult(int Sent, int FlaggedUnanswered);

// Lembrete 24 horas antes. Quem não responder até o prazo de cancelamento (4 horas antes)
// continua com a consulta marcada, mas fica sinalizado para a clínica.
public class AppointmentRemindersUseCase
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly IPatientNotificationService _notificationService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AppointmentRemindersUseCase> _logger;

    public AppointmentRemindersUseCase(
        IAppointmentRepository appointmentRepository,
        IPatientNotificationService notificationService,
        TimeProvider timeProvider,
        ILogger<AppointmentRemindersUseCase>? logger = null)
    {
        _appointmentRepository = appointmentRepository;
        _notificationService = notificationService;
        _timeProvider = timeProvider;
        _logger = logger ?? NullLogger<AppointmentRemindersUseCase>.Instance;
    }

    public async Task<ReminderRunResult> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var sent = 0;

        var due = await _appointmentRepository.ListWithoutReminderAsync(
            nowUtc, nowUtc.Add(SchedulingPolicy.ReminderLeadTime));

        foreach (var appointment in due)
        {
            // Quem marcou a menos de 24 horas da consulta acabou de confirmar: não precisa de lembrete.
            if (appointment.CreatedAt > appointment.StartAt.Subtract(SchedulingPolicy.ReminderLeadTime))
                continue;

            try
            {
                await _notificationService.SendAppointmentReminderAsync(appointment.AppointmentId, cancellationToken);
                appointment.MarkReminderSent(nowUtc);
                sent++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(exception,
                    "Falha ao enviar o lembrete da consulta {AppointmentId}; será tentado de novo.",
                    appointment.AppointmentId);
            }
        }

        var unanswered = await _appointmentRepository.ListUnansweredRemindersAsync(
            nowUtc.Add(SchedulingPolicy.PatientChangeDeadline));

        foreach (var appointment in unanswered)
            appointment.MarkReminderUnanswered();

        if (sent > 0 || unanswered.Count > 0)
            await _appointmentRepository.SaveChangesAsync();

        return new ReminderRunResult(sent, unanswered.Count);
    }
}
