using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IAppointmentRepository
{
    Task<Appointment?> GetByIdAsync(Guid appointmentId);

    Task<Appointment?> GetByIdempotencyKeyAsync(string idempotencyKey);

    // Consultas que ocupam o horário: confirmadas ou pendentes com reserva ainda válida.
    Task<IReadOnlyList<Appointment>> ListOccupyingAsync(
        Guid professionalId,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime nowUtc);

    // Consultas ativas (pendentes ou confirmadas) que se sobrepõem ao período.
    Task<IReadOnlyList<Appointment>> ListActiveOverlappingAsync(
        Guid professionalId,
        DateTime fromUtc,
        DateTime toUtc);

    // Quantas remarcações o paciente fez no período (novas consultas criadas a partir de outra).
    Task<int> CountReschedulesByPatientAsync(
        Guid patientId,
        DateTime fromUtc,
        DateTime toUtc);

    // Reservas pendentes cujo prazo de 30 minutos já passou.
    Task<IReadOnlyList<Appointment>> ListExpiredHoldsAsync(DateTime nowUtc);

    // Consultas confirmadas que começam no período e ainda não receberam lembrete.
    Task<IReadOnlyList<Appointment>> ListWithoutReminderAsync(DateTime fromUtc, DateTime toUtc);

    // Consultas confirmadas com lembrete enviado, sem resposta e ainda não sinalizadas, que começam até a data.
    Task<IReadOnlyList<Appointment>> ListUnansweredRemindersAsync(DateTime startsBeforeUtc);

    // Consultas cujo evento no Google Agenda está fora de sincronia:
    // confirmadas e futuras sem evento, ou encerradas que ainda têm evento.
    Task<IReadOnlyList<Appointment>> ListCalendarOutOfSyncAsync(DateTime nowUtc);

    // Agenda do profissional no período (para a clínica acompanhar).
    Task<IReadOnlyList<Appointment>> ListByProfessionalAsync(Guid professionalId, DateTime fromUtc, DateTime toUtc);

    // Próximas consultas ativas dos pacientes na clínica (confirmadas ou com reserva válida), com
    // paciente, serviço e profissional carregados. Usada pelo assistente para "minhas consultas".
    Task<IReadOnlyList<Appointment>> ListUpcomingByPatientsAsync(
        Guid clinicId, IReadOnlyCollection<Guid> patientIds, DateTime nowUtc);

    Task AddAsync(Appointment appointment);

    Task SaveChangesAsync();
}
