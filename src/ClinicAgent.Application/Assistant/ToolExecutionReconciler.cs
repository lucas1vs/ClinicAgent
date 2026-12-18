using System.Text.Json;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Application.Assistant;

// Descobre o estado real de uma operação que ficou em Started (resultado desconhecido), olhando o banco,
// que é a fonte da verdade das consultas. Nunca executa a operação de novo.
// - Marcar / Remarcar: a consulta criada guarda a chave de idempotência; existe = feito.
// - Confirmar: a consulta está Confirmed = feito; Pending ou Expired = não feito.
// - Cancelar: a consulta está Cancelled = feito; Pending ou Confirmed = não feito.
// - Qualquer outro caso: Unknown (a conversa vai para a clínica).
// O Google Agenda não entra aqui: ele é sincronizado a partir do banco (CalendarSync + rotina automática).
public sealed class ToolExecutionReconciler
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly IClinicRepository _clinicRepository;
    private readonly TimeProvider _timeProvider;

    public ToolExecutionReconciler(
        IAppointmentRepository appointmentRepository,
        IClinicRepository clinicRepository,
        TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository;
        _clinicRepository = clinicRepository;
        _timeProvider = timeProvider;
    }

    public async Task ReconcileAsync(ToolExecution execution, Guid clinicId, string context)
    {
        if (execution.IsFinished)
            return;

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var clinic = await _clinicRepository.GetByIdAsync(clinicId);

        if (clinic is null)
        {
            execution.MarkUnknown($"{context}. Clínica não encontrada na verificação.", nowUtc);
            return;
        }

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(clinic.TimeZoneId);

        switch (execution.ToolName)
        {
            case "MarcarConsulta":
            case "RemarcarConsulta":
            {
                var created = await _appointmentRepository.GetByIdempotencyKeyAsync(execution.IdempotencyKey);

                if (created is not null)
                    execution.MarkSucceeded(Serialize(ToolResult<AppointmentInfo>.Ok(SchedulingTools.ToInfo(created, timeZone))), nowUtc);
                else
                    execution.MarkNotExecuted($"{context}. Verificado: nenhuma consulta criada.", nowUtc);

                return;
            }

            case "ConfirmarConsulta":
            case "CancelarConsulta":
            {
                var appointment = execution.TargetAppointmentId is { } id
                    ? await _appointmentRepository.GetByIdAsync(id)
                    : null;

                if (appointment is null)
                {
                    execution.MarkUnknown($"{context}. Consulta não encontrada na verificação.", nowUtc);
                    return;
                }

                var confirm = execution.ToolName == "ConfirmarConsulta";
                var done = confirm
                    ? appointment.Status == AppointmentStatus.Confirmed
                    : appointment.Status == AppointmentStatus.Cancelled;
                var notDone = confirm
                    ? appointment.Status is AppointmentStatus.Pending or AppointmentStatus.Expired
                    : appointment.Status is AppointmentStatus.Pending or AppointmentStatus.Confirmed;

                if (done)
                {
                    var result = confirm
                        ? Serialize(ToolResult<AppointmentInfo>.Ok(SchedulingTools.ToInfo(appointment, timeZone)))
                        : Serialize(ToolResult<string>.Ok("Consulta cancelada."));
                    execution.MarkSucceeded(result, nowUtc);
                }
                else if (notDone)
                {
                    execution.MarkNotExecuted($"{context}. Verificado: a consulta está {appointment.Status}.", nowUtc);
                }
                else
                {
                    execution.MarkUnknown($"{context}. A consulta está {appointment.Status}; não dá para concluir.", nowUtc);
                }

                return;
            }

            default:
                execution.MarkUnknown($"{context}. Ferramenta sem verificação.", nowUtc);
                return;
        }
    }

    private static string Serialize<T>(ToolResult<T> result) =>
        JsonSerializer.Serialize(result, AIJsonUtilities.DefaultOptions);
}
